// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Primitives;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.Github;
using Snap.Hutao.Server.Service.OAuth;
using System.Globalization;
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
        registrations.AddSingleton(_ => new HttpClient(github));
        registrations.AddDbContext<AppDbContext>(db => db.UseSqlite(connection));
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
        Dictionary<string, StringValues> authorization = await StartAsync(controller, register: true);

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

        controller = CreateController(scope.ServiceProvider, user.Id);
        await controller.UnbindAsync(OAuthProviderKind.Github);
        Assert.Empty(await db.OAuthBindIdentities.AsNoTracking().ToArrayAsync());

        PassportService passports = scope.ServiceProvider.GetRequiredService<PassportService>();
        Assert.True((await passports.ResetPasswordAsync(new Passport
        {
            UserName = user.UserName!,
            Password = "NewPass!123",
        }, deviceInfo: null)).Success);
    }

    [Fact]
    public async Task ExistingPassportRequiresAuthenticatedBinding()
    {
        using IServiceScope scope = services.CreateScope();
        UserManager<HutaoUser> users = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();
        HutaoUser user = new() { UserName = "NEW@example.com", IsMaintainer = true };
        Assert.True((await users.CreateAsync(user, "Existing!123")).Succeeded);

        OAuthController controller = CreateController(scope.ServiceProvider);
        Assert.IsType<BadRequestObjectResult>(await CompleteAsync(controller, await StartAsync(controller, register: true)));
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Empty(await db.OAuthBindIdentities.ToArrayAsync());
        Assert.Empty(await db.RefreshTokens.ToArrayAsync());
        Assert.False(user.EmailConfirmed);
        Assert.Null(user.Email);

        controller = CreateController(scope.ServiceProvider, user.Id);
        Assert.Equal(Callback, Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller))).Url);
        Assert.Equal(user.Id, (await db.OAuthBindIdentities.SingleAsync()).UserId);
        Assert.Equal(1, github.EmailRequests);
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
        var authorization = await StartAsync(controller, register: true);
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
        Assert.IsType<BadRequestObjectResult>(await controller.RequestAuthAsync(OAuthProviderKind.Github, "test-device", "", "", Callback, true));
        options.Github.RegistrationEnabled = true;
        Assert.IsType<BadRequestObjectResult>(await controller.RequestAuthAsync(OAuthProviderKind.Github, "test-device", "", "", "https://example.com", true));
        Assert.IsType<BadRequestObjectResult>(await controller.BindGitHubCallbackAsync("test-code", "invalid-state"));
        Assert.Equal(0, github.TokenRequests);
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
        var authorization = await StartAsync(controller, register: true);
        await Assert.ThrowsAsync<DbUpdateException>(async () => await CompleteAsync(controller, authorization));
        Assert.Empty(await db.Users.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.RegistrationRecords.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.RefreshTokens.AsNoTracking().ToArrayAsync());
        Assert.Empty(await db.OAuthBindIdentities.AsNoTracking().ToArrayAsync());

        await db.Database.ExecuteSqlRawAsync("DROP TRIGGER test_reject_binding");
        using IServiceScope retry = services.CreateScope();
        controller = CreateController(retry.ServiceProvider);
        Assert.IsType<RedirectResult>(await CompleteAsync(controller, await StartAsync(controller, register: true)));
    }

    private static OAuthController CreateController(IServiceProvider services, int? userId = null)
    {
        DefaultHttpContext http = new() { RequestServices = services };
        if (userId is { } id)
        {
            http.User = new(new ClaimsIdentity([new(PassportClaimTypes.UserId, id.ToString(CultureInfo.InvariantCulture))], "test"));
        }

        return new(services) { ControllerContext = new() { HttpContext = http } };
    }

    private static async Task<Dictionary<string, StringValues>> StartAsync(OAuthController controller, bool register = false)
    {
        IActionResult action = await controller.RequestAuthAsync(OAuthProviderKind.Github, "test-device", "Hutao", "Windows", Callback, register);
        return QueryHelpers.ParseQuery(new Uri(Assert.IsType<RedirectResult>(action).Url).Query);
    }

    private static Task<IActionResult> CompleteAsync(OAuthController controller, Dictionary<string, StringValues> authorization)
    {
        return controller.BindGitHubCallbackAsync("test-code", authorization["state"].ToString());
    }

    private sealed class GithubHandler : HttpMessageHandler
    {
        public bool PrimaryVerified { get; set; } = true;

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
                return new(HttpStatusCode.OK) { Content = JsonContent.Create(new { node_id = "test-github-node", login = "test-user" }) };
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
