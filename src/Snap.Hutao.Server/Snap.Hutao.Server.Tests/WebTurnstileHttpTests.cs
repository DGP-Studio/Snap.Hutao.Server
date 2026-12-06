// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Snap.Hutao.Server.Service.Expire;
using Snap.Hutao.Server.Service.Licensing;
using Snap.Hutao.Server.Service.Redeem;
using Snap.Hutao.Server.Service.Turnstile;
using System.IdentityModel.Tokens.Jwt;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class WebTurnstileHttpTests
{
    private static readonly SymmetricSecurityKey SigningKey = new(Encoding.UTF8.GetBytes("synthetic-test-signing-key-only-1234567890"));

    [Fact]
    public async Task PublicConfigReusesLegacyKeysAndRemainsAvailableWithExportDisabled()
    {
        using ExportTestEnvironment environment = new();
        environment.Options.GachaWebExport.Enabled = false;
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage config = await client.GetAsync("/Turnstile/Config");
        Assert.Equal("no-store", config.Headers.CacheControl?.ToString());
        string body = await config.Content.ReadAsStringAsync();
        Assert.DoesNotContain("test-secret", body);
        using JsonDocument configBody = JsonDocument.Parse(body);
        JsonElement data = configBody.RootElement.GetProperty("data");
        Assert.True(data.GetProperty("Enabled").GetBoolean());
        Assert.Equal("test-site", data.GetProperty("SiteKey").GetString());
        using HttpResponseMessage exportConfig = await client.GetAsync("/GachaLog/WebExport/Config");
        using JsonDocument exportBody = JsonDocument.Parse(await exportConfig.Content.ReadAsStringAsync());
        Assert.False(exportBody.RootElement.GetProperty("data").GetProperty("Enabled").GetBoolean());
    }

    [Theory]
    [InlineData("license_application", ReturnCode.AlreadyAppliedForLicense)]
    [InlineData("redeem", ReturnCode.CaptchaVerifyFailed)]
    [InlineData("gacha_export", ReturnCode.CaptchaVerifyFailed)]
    public async Task LicenseApplicationValidatesItsActionBeforeProcessing(string action, ReturnCode expected)
    {
        using ExportTestEnvironment environment = new();
        environment.Handler.Payload = JsonSerializer.Serialize(new { success = true, hostname = "export.example.com", action });
        environment.Context.Licenses.Add(new() { UserId = 1, ProjectUrl = "https://example.com/project", ApprovalCode = "synthetic-test-approval" });
        environment.Context.SaveChanges();
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/Accession/ApplyOpenSourceLicense", new { UserName = "owner@example.com", ProjectUrl = "https://example.com/project", Token = "synthetic-turnstile-token" });
        Assert.Equal(expected, await CodeAsync(response));
        Assert.Equal(1, environment.Context.Licenses.Count());
    }

    [Theory]
    [InlineData("redeem", ReturnCode.RedeemCodeInvalid)]
    [InlineData("license_application", ReturnCode.CaptchaVerifyFailed)]
    [InlineData("gacha_export", ReturnCode.CaptchaVerifyFailed)]
    public async Task AnonymousRedemptionRequiresRedeemActionBeforeUsingCode(string action, ReturnCode expected)
    {
        using ExportTestEnvironment environment = new();
        environment.Context.ClientUserAgentPolicies.Single().EnabledEndpointsJson = """["POST /Redeem/Use"]""";
        environment.Context.SaveChanges();
        environment.Handler.Payload = JsonSerializer.Serialize(new { success = true, hostname = "export.example.com", action });
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/Redeem/Use", new { username = "owner@example.com", code = "invalid", Token = "synthetic-turnstile-token" });
        Assert.Equal(expected, await CodeAsync(response));
        Assert.Empty(environment.Context.RedeemCodeUseItems);
    }

    [Fact]
    public async Task AnonymousRequestsWithoutTokensFailAndForgedBearerCannotBypassVerification()
    {
        using ExportTestEnvironment environment = new();
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage license = await client.PostAsJsonAsync("/Accession/ApplyOpenSourceLicense", new { UserName = "owner@example.com", ProjectUrl = "https://example.com/project", Token = "" });
        Assert.Equal(ReturnCode.CaptchaVerifyFailed, await CodeAsync(license));
        using HttpResponseMessage redeem = await client.PostAsJsonAsync("/Redeem/Use", new { username = "owner@example.com", code = "invalid" });
        Assert.Equal(ReturnCode.CaptchaVerifyFailed, await CodeAsync(redeem));
        client.DefaultRequestHeaders.Authorization = new("Bearer", "synthetic-invalid-credential");
        using HttpResponseMessage forged = await client.PostAsJsonAsync("/Redeem/Use", new { code = "invalid" });
        Assert.Equal(ReturnCode.NoUserIdentity, await CodeAsync(forged));
        Assert.Equal(0, environment.Handler.Calls);
    }

    [Fact]
    public async Task AuthenticatedClientsCanStillRedeemForThemselvesWithoutCaptcha()
    {
        using ExportTestEnvironment environment = new();
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        JwtSecurityToken credential = new(claims: [new Claim(PassportClaimTypes.UserId, "1")], expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(SigningKey, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(credential));
        using HttpResponseMessage response = await client.PostAsJsonAsync("/Redeem/Use", new { code = "invalid" });
        Assert.Equal(ReturnCode.RedeemCodeInvalid, await CodeAsync(response));
        Assert.Equal(0, environment.Handler.Calls);
    }

    [Fact]
    public async Task EnabledPolicyRejectsAuthenticatedDesktopRedemptionWithoutAnAllowedUserAgent()
    {
        using ExportTestEnvironment environment = new();
        var policy = environment.Context.ClientUserAgentPolicies.Single();
        policy.EnabledEndpointsJson = """["POST /Redeem/Use"]""";
        policy.RulesJson = "[]";
        environment.Context.SaveChanges();
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        JwtSecurityToken credential = new(claims: [new Claim(PassportClaimTypes.UserId, "1")], expires: DateTime.UtcNow.AddMinutes(5), signingCredentials: new(SigningKey, SecurityAlgorithms.HmacSha256));
        client.DefaultRequestHeaders.Authorization = new("Bearer", new JwtSecurityTokenHandler().WriteToken(credential));
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Snap Hutao/1.17.1.0");
        using HttpResponseMessage response = await client.PostAsJsonAsync("/Redeem/Use", new { code = "invalid" });
        Assert.Equal(ReturnCode.ClientUserAgentNotAllowed, await CodeAsync(response));
        Assert.Equal(0, environment.Handler.Calls);
    }

    private static async Task<ReturnCode> CodeAsync(HttpResponseMessage response)
    {
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        return (ReturnCode)body.RootElement.GetProperty("retcode").GetInt32();
    }

    private static TestServer CreateServer(ExportTestEnvironment environment)
    {
        return new(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddSingleton(environment.Options);
            services.AddSingleton(environment.Context);
            services.AddTransient<WebExportFilter>();
            services.AddSingleton(environment.Settings);
            services.AddSingleton(new TurnstileService(new HttpClient(environment.Handler), environment.Settings));
            services.AddHttpClient();
            services.AddScoped<MailService>();
            services.AddScoped<AccessionService>();
            services.AddScoped<RedeemService>();
            services.AddScoped<ClientUserAgentService>();
            services.AddSingleton<GachaLogExpireService>();
            services.AddSingleton<CdnExpireService>();
            services.AddIdentityCore<HutaoUser>().AddEntityFrameworkStores<Snap.Hutao.Server.Model.Context.AppDbContext>();
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new() { IssuerSigningKey = SigningKey, ValidateIssuerSigningKey = true, ValidateIssuer = false, ValidateAudience = false };
            });
            services.AddAuthorization();
            services.AddControllers().AddApplicationPart(typeof(TurnstileController).Assembly).AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = null);
        }).Configure(app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        }));
    }
}
