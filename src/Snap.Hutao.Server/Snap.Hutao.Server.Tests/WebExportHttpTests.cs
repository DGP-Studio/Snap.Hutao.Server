// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class WebExportHttpTests
{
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

    private static TestServer CreateServer(ExportTestEnvironment environment, bool registerService = true)
    {
        return new(new WebHostBuilder().ConfigureServices(services =>
        {
            services.AddSingleton(environment.Options);
            services.AddTransient<WebExportFilter>();
            services.AddTransient<ValidateGachaLogPermission>();
            services.AddSingleton(environment.Context);
            services.AddMemoryCache();
            services.AddScoped<GachaLogService>();
            if (registerService) services.AddSingleton(environment.Service);
            services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
            {
                options.TokenValidationParameters = new()
                {
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("synthetic-test-signing-key-only-1234567890")),
                    ValidateIssuerSigningKey = true,
                    ValidateIssuer = false,
                    ValidateAudience = false,
                };
            });
            services.AddAuthorization();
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
