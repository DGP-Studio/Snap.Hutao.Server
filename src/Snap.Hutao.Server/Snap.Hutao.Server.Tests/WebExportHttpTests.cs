// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class WebExportHttpTests
{
    private static readonly SymmetricSecurityKey TestSigningKey = new(Encoding.UTF8.GetBytes("synthetic-test-signing-key-only-1234567890"));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PassportOwnerCanRestoreAllSelectedUidsWithOrWithoutActiveService(bool active)
    {
        using ExportTestEnvironment environment = new();
        environment.Options.GachaWebExport.Enabled = false;
        if (active)
        {
            environment.Context.Users.Find(1)!.GachaLogExpireAt = DateTimeOffset.UtcNow.AddDays(1).ToUnixTimeSeconds();
            await environment.Context.SaveChangesAsync();
        }

        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", PassportToken(1));
        using HttpResponseMessage entries = await client.GetAsync("/GachaLog/Restore/Entries");
        JsonElement list = (await ReadAsync(entries)).GetProperty("data");
        Assert.Equal(new[] { "100000001", "100000002" }, list.EnumerateArray().Select(e => e.GetProperty("Uid").GetString()));
        Assert.Equal(new[] { 2, 1 }, list.EnumerateArray().Select(e => e.GetProperty("ItemCount").GetInt32()));

        using HttpResponseMessage download = await client.PostAsJsonAsync("/GachaLog/Restore/Download", new { Uids = new[] { "100000001", "100000002" } });
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        JsonElement result = await ReadAsync(download);
        Assert.Equal("v4.1", result.GetProperty("info").GetProperty("version").GetString());
        JsonElement accounts = result.GetProperty("hk4e");
        Assert.Equal(2, accounts.GetArrayLength());
        Assert.Equal(2, accounts[0].GetProperty("list").GetArrayLength());
        Assert.Equal("9007199254740993", accounts[0].GetProperty("list")[0].GetProperty("id").GetString());
        Assert.Single(accounts[1].GetProperty("list").EnumerateArray());

        using HttpResponseMessage legacyEntries = await client.GetAsync("/GachaLog/Entries");
        Assert.Equal((int)(active ? ReturnCode.Success : ReturnCode.GachaLogServiceNotAllowed), (await ReadAsync(legacyEntries)).GetProperty("retcode").GetInt32());
    }

    [Fact]
    public async Task RestoreRequiresPassportAndRejectsTheEntireSelectionWhenAnyUidIsForeign()
    {
        using ExportTestEnvironment environment = new();
        environment.Context.Users.Add(new HutaoUser { Id = 3, UserName = "empty@example.com", NormalizedUserName = "EMPTY@EXAMPLE.COM" });
        await environment.Context.SaveChangesAsync();
        using TestServer server = CreateServer(environment, usePassportResponse: true);
        using HttpClient client = server.CreateClient();
        string webToken = ExportSecurity.CreateToken();
        await environment.Store.SaveSessionAsync(ExportSecurity.Hash(webToken), environment.Identity);
        client.DefaultRequestHeaders.Add(ExportSecurity.TokenHeader, webToken);
        using HttpResponseMessage anonymous = await client.GetAsync("/GachaLog/Restore/Entries");
        Assert.Equal((int)ReturnCode.LoginFail, (await ReadAsync(anonymous)).GetProperty("retcode").GetInt32());

        client.DefaultRequestHeaders.Authorization = new("Bearer", PassportToken(3));
        using HttpResponseMessage empty = await client.GetAsync("/GachaLog/Restore/Entries");
        Assert.Empty((await ReadAsync(empty)).GetProperty("data").EnumerateArray());

        client.DefaultRequestHeaders.Authorization = new("Bearer", PassportToken(1));
        using HttpResponseMessage forbidden = await client.PostAsJsonAsync("/GachaLog/Restore/Download", new { Uids = new[] { "100000001", "100000003" } });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Null(forbidden.Content.Headers.ContentDisposition);
        Assert.Equal((int)ReturnCode.InvalidQueryString, (await ReadAsync(forbidden)).GetProperty("retcode").GetInt32());

        client.DefaultRequestHeaders.Authorization = new("Bearer", PassportToken(4));
        using HttpResponseMessage deleted = await client.GetAsync("/GachaLog/Restore/Entries");
        Assert.Equal(HttpStatusCode.Unauthorized, deleted.StatusCode);
        Assert.Equal((int)ReturnCode.LoginFail, (await ReadAsync(deleted)).GetProperty("retcode").GetInt32());
    }

    [Fact]
    public async Task RegisteredAndUnknownEmailsReturnTheSamePublicResponseWithoutMailingUnknownAccounts()
    {
        using ExportTestEnvironment registered = new();
        using ExportTestEnvironment unknown = new();
        unknown.Mailer.Fail = true;
        using TestServer registeredServer = CreateServer(registered);
        using TestServer unknownServer = CreateServer(unknown);
        using HttpClient registeredClient = registeredServer.CreateClient();
        using HttpClient unknownClient = unknownServer.CreateClient();
        using HttpResponseMessage knownSend = await registeredClient.PostAsJsonAsync("/GachaLog/WebExport/SendCode", new { Email = "owner@example.com", TurnstileToken = "synthetic-turnstile-token" });
        using HttpResponseMessage unknownSend = await unknownClient.PostAsJsonAsync("/GachaLog/WebExport/SendCode", new { Email = "unknown@example.com", TurnstileToken = "synthetic-turnstile-token" });
        Assert.Equal(HttpStatusCode.OK, knownSend.StatusCode);
        Assert.Equal(knownSend.StatusCode, unknownSend.StatusCode);
        Assert.Equal("no-store", unknownSend.Headers.CacheControl?.ToString());
        JsonElement knownBody = await ReadAsync(knownSend);
        JsonElement unknownBody = await ReadAsync(unknownSend);
        Assert.Equal(0, unknownBody.GetProperty("retcode").GetInt32());
        Assert.Equal(knownBody.GetProperty("message").GetString(), unknownBody.GetProperty("message").GetString());
        JsonElement knownData = knownBody.GetProperty("data");
        JsonElement unknownData = unknownBody.GetProperty("data");
        Assert.Equal(knownData.EnumerateObject().Select(property => property.Name), unknownData.EnumerateObject().Select(property => property.Name));
        Assert.Equal(60, unknownData.GetProperty("RetryAfter").GetInt32());
        Assert.Equal(knownData.GetProperty("RetryAfter").GetInt32(), unknownData.GetProperty("RetryAfter").GetInt32());
        Assert.True(ExportSecurity.IsToken(unknownData.GetProperty("RequestId").GetString()));
        Assert.NotNull(registered.Mailer.Code);
        Assert.Null(unknown.Mailer.Code);
        Assert.Null(unknown.Mailer.Address);

        string wrongCode = registered.Mailer.Code == "000000" ? "000001" : "000000";
        using HttpResponseMessage knownVerify = await registeredClient.PostAsJsonAsync("/GachaLog/WebExport/VerifyCode", new { RequestId = knownData.GetProperty("RequestId").GetString(), Code = wrongCode });
        using HttpResponseMessage unknownVerify = await unknownClient.PostAsJsonAsync("/GachaLog/WebExport/VerifyCode", new { RequestId = unknownData.GetProperty("RequestId").GetString(), Code = wrongCode });
        Assert.Equal(HttpStatusCode.BadRequest, knownVerify.StatusCode);
        Assert.Equal(knownVerify.StatusCode, unknownVerify.StatusCode);
        Assert.Equal(await knownVerify.Content.ReadAsStringAsync(), await unknownVerify.Content.ReadAsStringAsync());
    }

    [Theory]
    [InlineData("owner@example.com")]
    [InlineData("unknown@example.com")]
    public async Task SendRateLimitDoesNotDependOnAccountExistence(string email)
    {
        using ExportTestEnvironment environment = new();
        environment.Store.RetryAfter = 60;
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage response = await client.PostAsJsonAsync("/GachaLog/WebExport/SendCode", new { Email = email, TurnstileToken = "synthetic-turnstile-token" });
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("60", response.Headers.GetValues("Retry-After").Single());
        Assert.Equal("发送请求过于频繁，请稍后重试。", (await ReadAsync(response)).GetProperty("message").GetString());
        Assert.Null(environment.Mailer.Code);
    }

    [Fact]
    public async Task HttpEmailFlowDownloadsAttachmentAndCannotAuthorizeClientApis()
    {
        using ExportTestEnvironment environment = new();
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage send = await client.PostAsJsonAsync("/GachaLog/WebExport/SendCode", new { Email = "owner@example.com", TurnstileToken = "synthetic-turnstile-token" });
        Assert.Equal(HttpStatusCode.OK, send.StatusCode);
        Assert.Equal("no-store", send.Headers.CacheControl?.ToString());
        string requestId = (await ReadAsync(send)).GetProperty("data").GetProperty("RequestId").GetString()!;
        using HttpResponseMessage verify = await client.PostAsJsonAsync("/GachaLog/WebExport/VerifyCode", new { RequestId = requestId, Code = environment.Mailer.Code });
        string token = (await ReadAsync(verify)).GetProperty("data").GetProperty("Token").GetString()!;
        client.DefaultRequestHeaders.Add(ExportSecurity.TokenHeader, token);
        using HttpResponseMessage entries = await client.GetAsync("/GachaLog/WebExport/Entries");
        Assert.Equal(2, (await ReadAsync(entries)).GetProperty("data").GetArrayLength());
        using HttpResponseMessage download = await client.PostAsJsonAsync("/GachaLog/WebExport/Download", new { Uids = new[] { "100000001", "100000002" } });
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/json", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", download.Content.Headers.ContentDisposition?.DispositionType);
        Assert.StartsWith("SnapHutao-UIGF-", download.Content.Headers.ContentDisposition!.FileName);
        Assert.Equal("no-store", download.Headers.CacheControl?.ToString());
        Assert.Equal("v4.1", (await ReadAsync(download)).GetProperty("info").GetProperty("version").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/GachaLog/Entries")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/GachaLog/Entries")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/GachaLog/WebExport/Logout", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/GachaLog/WebExport/Entries")).StatusCode);
    }

    [Fact]
    public async Task DisabledConfigDoesNotResolveDatabaseAndOtherActionsFailClosed()
    {
        using ExportTestEnvironment environment = new();
        environment.Options.GachaWebExport.Enabled = false;
        using TestServer server = CreateServer(environment, registerService: false);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage config = await client.GetAsync("/GachaLog/WebExport/Config");
        Assert.False((await ReadAsync(config)).GetProperty("data").GetProperty("Enabled").GetBoolean());
        using HttpResponseMessage entries = await client.GetAsync("/GachaLog/WebExport/Entries");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, entries.StatusCode);
        Assert.Equal("no-store", entries.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task InvalidBodiesAreNotCachedAndFailedDownloadsReturnErrorsNotFiles()
    {
        using ExportTestEnvironment environment = new();
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage invalid = await client.PostAsJsonAsync("/GachaLog/WebExport/VerifyCode", new { RequestId = "invalid", Code = "x" });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal("no-store", invalid.Headers.CacheControl?.ToString());
        Assert.NotEqual(0, (await ReadAsync(invalid)).GetProperty("retcode").GetInt32());
        string token = ExportSecurity.CreateToken();
        await environment.Store.SaveSessionAsync(ExportSecurity.Hash(token), environment.Identity);
        client.DefaultRequestHeaders.Add(ExportSecurity.TokenHeader, token);
        using HttpResponseMessage forbidden = await client.PostAsJsonAsync("/GachaLog/WebExport/Download", new { Uids = new[] { "100000001", "100000003" } });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Null(forbidden.Content.Headers.ContentDisposition);
        Assert.NotEqual(0, (await ReadAsync(forbidden)).GetProperty("retcode").GetInt32());
        Assert.Equal("no-store", forbidden.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task DependencyErrorsAreSanitized()
    {
        using ExportTestEnvironment environment = new();
        using TestServer server = CreateServer(environment, registerService: false);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage entries = await client.GetAsync("/GachaLog/WebExport/Entries");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, entries.StatusCode);
        string body = await entries.Content.ReadAsStringAsync();
        Assert.DoesNotContain("GachaWebExportService", body);
        Assert.DoesNotContain("InvalidOperationException", body);
    }

    [Fact]
    public async Task SwaggerDocumentsExportHeaderWithoutPassportBearerRequirement()
    {
        using ExportTestEnvironment environment = new();
        using TestServer server = CreateServer(environment);
        using HttpClient client = server.CreateClient();
        using HttpResponseMessage response = await client.GetAsync("/swagger/GachaLog/swagger.json");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement paths = (await ReadAsync(response)).GetProperty("paths");
        JsonElement download = paths.GetProperty("/GachaLog/WebExport/Download").GetProperty("post");
        Assert.True(!download.TryGetProperty("security", out JsonElement security) || security.GetArrayLength() == 0);
        Assert.Contains(download.GetProperty("parameters").EnumerateArray(), parameter => parameter.GetProperty("name").GetString() == ExportSecurity.TokenHeader && parameter.GetProperty("required").GetBoolean());
        foreach (string action in new[] { "Config", "SendCode", "VerifyCode", "Entries", "Download", "Logout" })
        {
            JsonElement operation = paths.GetProperty("/GachaLog/WebExport/" + action).EnumerateObject().First().Value;
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("summary").GetString()));
            Assert.False(string.IsNullOrWhiteSpace(operation.GetProperty("description").GetString()));
        }
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    private static string PassportToken(int userId)
    {
        JwtSecurityToken token = new(
            claims: [new Claim(PassportClaimTypes.UserId, userId.ToString(System.Globalization.CultureInfo.InvariantCulture))],
            expires: DateTime.UtcNow.AddMinutes(5),
            signingCredentials: new SigningCredentials(TestSigningKey, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    private static TestServer CreateServer(ExportTestEnvironment environment, bool registerService = true, bool usePassportResponse = false)
    {
        return new(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddSingleton(environment.Options);
            services.AddTransient<WebExportFilter>();
            services.AddTransient<ValidateGachaLogPermission>();
            services.AddSingleton(environment.Context);
            services.AddMemoryCache();
            services.AddScoped<GachaLogService>();
            services.AddScoped<GachaBackupService>();
            if (registerService) services.AddSingleton(environment.Service);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new()
                {
                    IssuerSigningKey = TestSigningKey,
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = false,
                    ValidateAudience = false,
                };
            });
            services.AddAuthorization();
            if (usePassportResponse) services.AddSingleton<IAuthorizationMiddlewareResultHandler, ResponseAuthorizationMiddlewareResultHandler>();
            services.AddControllers().AddApplicationPart(typeof(GachaWebExportController).Assembly).AddJsonOptions(options => options.JsonSerializerOptions.PropertyNamingPolicy = null);
            services.AddEndpointsApiExplorer();
            services.AddSwaggerGen(options =>
            {
                options.SwaggerDoc("GachaLog", new OpenApiInfo { Title = "Gacha export tests", Version = "1.0" });
                options.EnableAnnotations();
                options.OperationFilter<WebExportDocumentationFilter>();
            });
        }).Configure(app =>
        {
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            app.UseSwagger();
            app.UseEndpoints(endpoints => endpoints.MapControllers());
        }));
    }
}
