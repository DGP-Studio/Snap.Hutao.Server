// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Github;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.Github;
using Snap.Hutao.Server.Service.OAuth;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class GithubOAuthTests : IDisposable
{
    private const string Callback = "http://127.0.0.1:43000/oauth?source=hutao";

    private readonly SqliteConnection connection = new("Data Source=:memory:");
    private readonly GithubHandler github = new();
    private readonly RegistrationVerification registrationVerification = new();
    private readonly BindingWriteRace bindingWriteRace = new();
    private readonly AppOptions options = new()
    {
        Github = new() { ClientId = "test-client", ClientSecret = "test-secret", RegistrationEnabled = true },
        JwtRaw = new string('X', 64),
        OAuthStateEncryptKey = RandomNumberGenerator.GetBytes(32),
    };

    private readonly ServiceProvider services;

    public GithubOAuthTests()
    {
        connection.Open();
        ServiceCollection registrations = new();
        registrations.AddLogging();
        registrations.AddSingleton(options);
        registrations.AddSingleton<IPassportRegistrationVerification>(registrationVerification);
        registrations.AddSingleton(_ => new HttpClient(github));
        registrations.AddDbContext<AppDbContext>(db => db.UseSqlite(connection).AddInterceptors(bindingWriteRace));
        registrations.AddIdentityCore<HutaoUser>().AddEntityFrameworkStores<AppDbContext>();
        registrations.AddScoped<PassportService>();
        registrations.AddScoped<GithubApiService>();
        registrations.AddScoped<GithubService>();
        registrations.AddKeyedScoped<IOAuthProvider, GithubService>(OAuthProviderKind.Github);
        services = registrations.BuildServiceProvider();

        using IServiceScope scope = services.CreateScope();
        scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    public void Dispose()
    {
        services.Dispose();
        connection.Dispose();
    }

    [Fact]
    public async Task ExplicitRegistrationCreatesLinkedPasswordlessAccountAndSupportsLaterLogin()
    {
        using IServiceScope scope = services.CreateScope();
        OAuthController controller = CreateController(scope.ServiceProvider);
        Dictionary<string, StringValues> authorization = await StartRegistrationAsync(controller);

        Assert.Equal("S256", authorization["code_challenge_method"]);
        Assert.False(authorization.ContainsKey("scope"));
        string redirect = Assert.IsType<RedirectResult>(await CompleteAsync(controller, authorization)).Url;
        Assert.Equal(authorization["code_challenge"], github.ExchangedChallenge);
        var query = QueryHelpers.ParseQuery(new Uri(redirect).Query);
        Assert.Equal("hutao", query["source"]);
        Assert.False(string.IsNullOrEmpty(query["access_token"]));
        Assert.False(string.IsNullOrEmpty(query["refresh_token"]));

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        HutaoUser user = await db.Users.SingleAsync();
        Assert.Equal("new@example.com", user.UserName);
        Assert.Equal(user.UserName, user.Email);
        Assert.True(user.EmailConfirmed);
        Assert.Null(user.PasswordHash);
        Assert.True(user.GachaLogExpireAt > DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        Assert.Equal(user.GachaLogExpireAt, user.CdnExpireAt);
        Assert.Equal(user.Id, (await db.OAuthBindIdentities.SingleAsync()).UserId);
        Assert.Equal(user.UserName, (await db.RegistrationRecords.SingleAsync()).UserName);

        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller)));
        Assert.Equal(1, github.EmailRequests);
        Assert.Single(await db.Users.ToArrayAsync());
        Assert.Single(await db.OAuthBindIdentities.ToArrayAsync());

        OAuthController oldSession = await CreateAuthenticatedControllerAsync(scope.ServiceProvider, user.Id);
        var pendingBinding = await StartAsync(oldSession);
        Assert.IsType<ConflictObjectResult>(await oldSession.UnbindAsync(OAuthProviderKind.Github));
        Assert.Single(await db.OAuthBindIdentities.AsNoTracking().ToArrayAsync());

        PassportService passports = scope.ServiceProvider.GetRequiredService<PassportService>();
        string oldRefreshToken = query["refresh_token"].ToString();
        Assert.True(await db.RefreshTokens.AnyAsync(token => token.Token == oldRefreshToken));
        var recovery = await passports.ResetPasswordAsync(new Passport
        {
            UserName = user.UserName!,
            Password = "NewPass!123",
        }, new("recovery-device", "Hutao", "Windows"));
        Assert.True(recovery.Success);
        Assert.Equal(recovery.Token.RefreshToken, await db.RefreshTokens.Select(token => token.Token).SingleAsync());
        Assert.Null(await passports.RefreshTokenAsync(oldRefreshToken));
        Assert.NotNull(await passports.RefreshTokenAsync(recovery.Token.RefreshToken));

        controller = CreateController(scope.ServiceProvider);
        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller)));
        Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, await StartRegistrationAsync(controller)));
        Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, pendingBinding));
        Assert.IsType<UnauthorizedObjectResult>(
            await oldSession.RequestAuthAsync(OAuthProviderKind.Github, "test-device", "", "", Callback));
        Assert.Equal(user.Id, (await db.OAuthBindIdentities.AsNoTracking().SingleAsync()).UserId);

        var currentSession = await CreateAuthenticatedControllerAsync(scope.ServiceProvider, user.Id);
        Assert.IsType<RedirectResult>(await CompleteAsync(currentSession, await StartAsync(currentSession)));

        var legacy = await passports.ResetPasswordAsync(new Passport
        {
            UserName = user.UserName!,
            Password = "LegacyReset!123",
        }, deviceInfo: null);
        Assert.True(legacy.Success);
        Assert.NotEmpty(legacy.Token.AccessToken);
        Assert.Empty(await db.RefreshTokens.AsNoTracking().ToArrayAsync());
        Assert.Equal(user.Id, (await db.OAuthBindIdentities.AsNoTracking().SingleAsync()).UserId);
    }

    [Fact]
    public async Task InvalidRecoveryPasswordPreservesPasswordBindingAndRefreshToken()
    {
        using IServiceScope scope = services.CreateScope();
        UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        HutaoUser user = new() { UserName = "owner@example.com" };
        Assert.True((await users.CreateAsync(user, "Existing!123")).Succeeded);
        OAuthController controller = await CreateAuthenticatedControllerAsync(scope.ServiceProvider, user.Id);
        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller)));

        PassportService passports = scope.ServiceProvider.GetRequiredService<PassportService>();
        TokenResponse original = await passports.CreateTokenResponseAsync(user, new("old-device", "Hutao", "Windows"));
        var failed = await passports.ResetPasswordAsync(new Passport
        {
            UserName = user.UserName!,
            Password = "short",
        }, new("recovery-device", "Hutao", "Windows"));
        Assert.False(failed.Success);

        using IServiceScope confirmation = services.CreateScope();
        AppDbContext db = confirmation.ServiceProvider.GetRequiredService<AppDbContext>();
        UserManager<HutaoUser> storedUsers = confirmation.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        Assert.True(await storedUsers.CheckPasswordAsync(await db.Users.SingleAsync(), "Existing!123"));
        Assert.Single(await db.OAuthBindIdentities.ToArrayAsync());
        Assert.Equal(original.RefreshToken, await db.RefreshTokens.Select(token => token.Token).SingleAsync());
    }

    [Fact]
    public async Task ExistingPassportRequiresAuthenticatedBinding()
    {
        using IServiceScope scope = services.CreateScope();
        UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        HutaoUser user = new() { UserName = "NEW@example.com", IsMaintainer = true };
        Assert.True((await users.CreateAsync(user, "Existing!123")).Succeeded);

        OAuthController controller = CreateController(scope.ServiceProvider);
        Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, await StartRegistrationAsync(controller)));
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.OAuthBindIdentities.ToArrayAsync());
        Assert.Empty(await db.RefreshTokens.ToArrayAsync());
        Assert.False(user.EmailConfirmed);
        Assert.Null(user.Email);

        controller = await CreateAuthenticatedControllerAsync(scope.ServiceProvider, user.Id);
        Assert.Equal(Callback, Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller))).Url);
        Assert.Equal(user.Id, (await db.OAuthBindIdentities.SingleAsync()).UserId);
        Assert.Equal(1, github.EmailRequests);
    }

    [Fact]
    public async Task BindingDifferentGithubAccountRequiresExplicitUnbind()
    {
        using IServiceScope scope = services.CreateScope();
        UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        HutaoUser user = new() { UserName = "owner@example.com" };
        Assert.True((await users.CreateAsync(user, "Existing!123")).Succeeded);

        OAuthController controller = await CreateAuthenticatedControllerAsync(scope.ServiceProvider, user.Id);
        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller)));
        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller)));

        github.NodeId = "second-github-node";
        var failed = Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, await StartAsync(controller)));
        Assert.Contains("Unlink the existing GitHub account", Assert.IsType<string>(failed.Value));
        await controller.GetBindStatusAsync(OAuthProviderKind.Github);

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal("test-github-node", (await db.OAuthBindIdentities.AsNoTracking().SingleAsync()).ProviderId);

        await controller.UnbindAsync(OAuthProviderKind.Github);
        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller)));
        Assert.Equal("second-github-node", (await db.OAuthBindIdentities.AsNoTracking().SingleAsync()).ProviderId);
    }

    [Theory]
    [InlineData("test-github-node", true)]
    [InlineData("other-github-node", false)]
    public async Task CompetingBindingKeepsTheFirstGithubAccount(string winningNodeId, bool sameGithubAccount)
    {
        using IServiceScope scope = services.CreateScope();
        UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        HutaoUser user = new() { UserName = "owner@example.com" };
        Assert.True((await users.CreateAsync(user)).Succeeded);

        bindingWriteRace.WinnerNodeId = winningNodeId;
        OAuthController controller = await CreateAuthenticatedControllerAsync(scope.ServiceProvider, user.Id);
        IActionResult outcome = await CompleteAsync(controller, await StartAsync(controller));
        if (sameGithubAccount)
        {
            Assert.IsType<RedirectResult>(outcome);
        }
        else
        {
            var failed = Assert.IsType<BadRequestObjectResult>(outcome);
            Assert.Contains("Unlink the existing GitHub account", Assert.IsType<string>(failed.Value));
        }

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(winningNodeId, (await db.OAuthBindIdentities.AsNoTracking().SingleAsync()).ProviderId);
    }

    [Fact]
    public async Task UnboundLoginAndUnverifiedPrimaryCannotRegister()
    {
        using IServiceScope scope = services.CreateScope();
        OAuthController controller = CreateController(scope.ServiceProvider);
        Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, await StartAsync(controller)));
        Assert.Equal(0, github.EmailRequests);

        github.PrimaryVerified = false;
        options.Github.RequestEmailScope = true;
        var authorization = await StartRegistrationAsync(controller);
        Assert.Equal("user:email", authorization["scope"]);
        Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, authorization));
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Users.ToArrayAsync());
        Assert.Empty(await db.OAuthBindIdentities.ToArrayAsync());
    }

    [Fact]
    public async Task RegistrationChecksConfigurationCallbackAndState()
    {
        using IServiceScope scope = services.CreateScope();
        OAuthController controller = CreateController(scope.ServiceProvider);
        options.Github.RegistrationEnabled = false;
        Assert.IsType<BadRequestObjectResult>(await controller.RequestRegistrationAsync(RegistrationRequest()));
        options.Github.RegistrationEnabled = true;
        Assert.IsType<BadRequestObjectResult>(await controller.RequestRegistrationAsync(RegistrationRequest("https://example.com")));
        Assert.IsType<BadRequestObjectResult>(await controller.RequestAuthAsync(OAuthProviderKind.Github, "test-device", "", "", Callback, true));
        Assert.IsType<BadRequestObjectResult>(await controller.BindGitHubCallbackAsync("test-code", "invalid-state"));
        Assert.Equal(0, github.TokenRequests);
    }

    [Fact]
    public async Task RegistrationRequiresSingleUseHutaoCodeForGithubPrimaryEmail()
    {
        using IServiceScope scope = services.CreateScope();
        OAuthController controller = CreateController(scope.ServiceProvider);
        Assert.IsType<BadRequestObjectResult>(await controller.RequestRegistrationAsync(RegistrationRequest()));

        registrationVerification.Email = "OTHER@EXAMPLE.COM";
        IActionResult started = await controller.RequestRegistrationAsync(RegistrationRequest(email: "other@example.com"));
        var query = QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(started).Url).Query);
        Assert.IsType<BadRequestObjectResult>(await controller.RequestRegistrationAsync(RegistrationRequest(email: "other@example.com")));
        Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, query));

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.Users.ToArrayAsync());
        Assert.Empty(await db.OAuthBindIdentities.ToArrayAsync());
    }

    [Fact]
    public async Task BindingWriteFailureRollsBackUserAndRegistrationBenefits()
    {
        using IServiceScope scope = services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TRIGGER test_reject_binding BEFORE INSERT ON OAuthBindIdentities
            BEGIN SELECT RAISE(ABORT, 'simulated database write failure'); END;
            """);

        OAuthController controller = CreateController(scope.ServiceProvider);
        var authorization = await StartRegistrationAsync(controller);
        await Assert.ThrowsAsync<DbUpdateException>(async () => await CompleteAsync(controller, authorization));
        Assert.Empty(await db.Users.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.RegistrationRecords.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.RefreshTokens.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.OAuthBindIdentities.AsNoTracking().ToArrayAsync());

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER test_reject_binding");
        using IServiceScope retry = services.CreateScope();
        controller = CreateController(retry.ServiceProvider);
        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartRegistrationAsync(controller)));
    }

    private static OAuthController CreateController(IServiceProvider services)
    {
        return new(services) { ControllerContext = new() { HttpContext = new DefaultHttpContext { RequestServices = services } } };
    }

    private static async Task<OAuthController> CreateAuthenticatedControllerAsync(IServiceProvider services, int userId)
    {
        PassportService passports = services.GetRequiredService<PassportService>();
        TokenResponse credential = await passports.CreateTokenResponseAsync(userId, deviceInfo: null);
        JwtSecurityToken token = new JwtSecurityTokenHandler().ReadJwtToken(credential.AccessToken);
        OAuthController controller = CreateController(services);
        controller.HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(token.Claims, "test"));
        return controller;
    }

    private static async Task<Dictionary<string, StringValues>> StartAsync(OAuthController controller)
    {
        IActionResult action = await controller.RequestAuthAsync(OAuthProviderKind.Github, "test-device", "Hutao", "Windows", Callback);
        return QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(action).Url).Query);
    }

    private static GithubRegistrationRequest RegistrationRequest(string callback = Callback, string email = "new@example.com")
    {
        return new()
        {
            Email = email,
            VerifyCode = "TEST9ABC",
            DeviceId = "test-device",
            DeviceName = "Hutao",
            DeviceOs = "Windows",
            Callback = callback,
        };
    }

    private async Task<Dictionary<string, StringValues>> StartRegistrationAsync(OAuthController controller)
    {
        registrationVerification.Email = "NEW@EXAMPLE.COM";
        IActionResult action = await controller.RequestRegistrationAsync(RegistrationRequest());
        return QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(action).Url).Query);
    }

    private static Task<IActionResult> CompleteAsync(OAuthController controller, Dictionary<string, StringValues> authorization)
    {
        return controller.BindGitHubCallbackAsync("test-code", authorization["state"].ToString());
    }

    private sealed class RegistrationVerification : IPassportRegistrationVerification
    {
        public string? Email { get; set; }

        public Task<bool> TryConsumeRegistrationCodeAsync(string normalizedUserName, string code)
        {
            if (Email == normalizedUserName && code == "TEST9ABC")
            {
                Email = null;
                return Task.FromResult(true);
            }

            return Task.FromResult(false);
        }
    }

    private sealed class BindingWriteRace : SaveChangesInterceptor
    {
        public string? WinnerNodeId { get; set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (WinnerNodeId is { } winnerNodeId && eventData.Context is { } db)
            {
                OAuthBindIdentity pending = db.ChangeTracker.Entries<OAuthBindIdentity>()
                    .Single(entry => entry.State == EntityState.Added).Entity;
                WinnerNodeId = null;
                // Commit the competing write after the callback's lookup and before its insert.
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO OAuthBindIdentities (UserId, ProviderKind, ProviderId, DisplayName, RefreshToken, CreatedAt, ExpiresAt)
                    VALUES ({pending.UserId}, {(int)pending.ProviderKind}, {winnerNodeId}, 'winner', '', 0, 0)
                    """, cancellationToken);
            }

            return result;
        }
    }

    private sealed class GithubHandler : HttpMessageHandler
    {
        public bool PrimaryVerified { get; set; } = true;

        public string NodeId { get; set; } = "test-github-node";

        public int EmailRequests { get; private set; }

        public int TokenRequests { get; private set; }

        public string? ExchangedChallenge { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == "/login/oauth/access_token")
            {
                TokenRequests++;
                Assert.Equal(HttpMethod.Post, request.Method);
                Assert.Empty(request.RequestUri.Query);
                var form = QueryHelpers.ParseQuery(await request.Content!.ReadAsStringAsync(cancellationToken));
                Assert.Equal("test-code", form["code"]);
                ExchangedChallenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(form["code_verifier"].ToString())));
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { access_token = "test-access", refresh_token = "test-refresh", refresh_token_expires_in = 10000 }) };
            }

            if (request.RequestUri.AbsolutePath == "/user")
            {
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { node_id = NodeId, login = "test-user" }) };
            }

            Assert.Equal("/user/emails", request.RequestUri.AbsolutePath);
            EmailRequests++;
            return new(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new[]
                {
                    new { email = "secondary@example.com", primary = false, verified = true },
                    new { email = "new@example.com", primary = true, verified = PrimaryVerified },
                }),
            };
        }
    }
}
