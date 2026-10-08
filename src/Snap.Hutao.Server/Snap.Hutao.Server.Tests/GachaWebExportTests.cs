// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class GachaWebExportTests
{
    [Fact]
    public async Task ExpiredOwnerCanListExcludedUidAndExportAllRecords()
    {
        using ExportTestEnvironment environment = new();
        await AssertExportAsync(environment);
    }

    [Fact]
    public async Task RejectsMixedOwnershipMissingUidAndEmptySelection()
    {
        using ExportTestEnvironment environment = new();
        Assert.Equal(403, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, ["100000001", "100000003"], default))).StatusCode);
        Assert.Equal(403, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, ["100000004"], default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, [], default))).StatusCode);
        Assert.Equal(400, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, [null!], default))).StatusCode);
    }

    [Fact]
    public async Task EmailFlowNormalizesUserNameAndConsumesCodeOnce()
    {
        using ExportTestEnvironment environment = new();
        string requestId = await environment.Service.SendCodeAsync("  Owner@Example.com  ", "synthetic-turnstile-token", "127.0.0.1", default);
        Assert.Equal("owner@example.com", environment.Mailer.Address);
        Assert.Matches("^[0-9]{6}$", environment.Mailer.Code!);
        string token = await environment.Service.VerifyCodeAsync(requestId, environment.Mailer.Code!, "127.0.0.1", default);
        Assert.Equal(environment.Identity, await environment.Service.AuthorizeAsync(token, default));
        await Assert.ThrowsAsync<WebExportException>(() => environment.Service.VerifyCodeAsync(requestId, environment.Mailer.Code!, "127.0.0.1", default));
        await environment.Service.LogoutAsync(token);
        Assert.Equal(401, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.AuthorizeAsync(token, default))).StatusCode);
    }

    [Fact]
    public async Task UnknownEmailReturnsRequestIdWithoutMailOrAuthorization()
    {
        using ExportTestEnvironment environment = new();
        string requestId = await environment.Service.SendCodeAsync("unknown@example.com", "synthetic-turnstile-token", "127.0.0.1", default);
        Assert.True(ExportSecurity.IsToken(requestId));
        Assert.Null(environment.Mailer.Code);
        await Assert.ThrowsAsync<WebExportException>(() => environment.Service.VerifyCodeAsync(requestId, "123456", "127.0.0.1", default));
    }

    [Fact]
    public async Task MailFailureCancelsReservedCode()
    {
        using ExportTestEnvironment environment = new();
        environment.Mailer.Fail = true;
        Assert.Equal(503, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.SendCodeAsync("owner@example.com", "synthetic-turnstile-token", "127.0.0.1", default))).StatusCode);
        Assert.True(environment.Store.Canceled);
    }

    [Theory]
    [InlineData("{\"success\":false}")]
    [InlineData("{\"success\":true,\"hostname\":\"evil.example.com\",\"action\":\"gacha_export\"}")]
    [InlineData("{\"success\":true,\"hostname\":\"export.example.com\",\"action\":\"registration\"}")]
    [InlineData("invalid-json")]
    [InlineData("[]")]
    public async Task TurnstileRejectsInvalidResponsesBeforeSendingMail(string payload)
    {
        using ExportTestEnvironment environment = new();
        environment.Handler.Payload = payload;
        Assert.Equal(400, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.SendCodeAsync("owner@example.com", "synthetic-turnstile-token", "127.0.0.1", default))).StatusCode);
        Assert.Null(environment.Mailer.Code);
    }

    [Fact]
    public async Task RateLimitPreventsMailAndReturnsRetryAfter()
    {
        using ExportTestEnvironment environment = new();
        environment.Store.RetryAfter = 60;
        var exception = await Assert.ThrowsAsync<WebExportException>(() => environment.Service.SendCodeAsync("owner@example.com", "synthetic-turnstile-token", "127.0.0.1", default));
        Assert.Equal(429, exception.StatusCode);
        Assert.Equal(60, exception.RetryAfter);
        Assert.Null(environment.Mailer.Code);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RenamedOrDeletedAccountInvalidatesSession(bool delete)
    {
        using ExportTestEnvironment environment = new();
        string token = ExportSecurity.CreateToken();
        await environment.Store.SaveSessionAsync(ExportSecurity.Hash(token), environment.Identity);
        if (delete) await environment.Context.Users.Where(user => user.Id == 1).ExecuteDeleteAsync();
        else await environment.Context.Users.Where(user => user.Id == 1).ExecuteUpdateAsync(update => update.SetProperty(user => user.NormalizedUserName, "CHANGED@EXAMPLE.COM"));
        Assert.Equal(401, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.AuthorizeAsync(token, default))).StatusCode);
        Assert.Null(await environment.Store.GetSessionAsync(ExportSecurity.Hash(token)));
    }

    [Fact]
    public async Task MissingSessionAndBearerShapeAreRejected()
    {
        using ExportTestEnvironment environment = new();
        foreach (string token in new[] { "", "synthetic-jwt", ExportSecurity.CreateToken() })
        {
            Assert.Equal(401, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.AuthorizeAsync(token, default))).StatusCode);
        }
    }

    [Fact]
    public async Task InvalidStoredRecordsFailWithoutSilentlyOmittingData()
    {
        using ExportTestEnvironment environment = new();
        await environment.Context.GachaItems.Where(item => item.UserId == 1).ExecuteUpdateAsync(update => update.SetProperty(item => item.ItemId, 0));
        Assert.Equal(422, (await Assert.ThrowsAsync<WebExportException>(() => environment.Service.ExportAsync(environment.Identity, ["100000001"], default))).StatusCode);
    }

    [Fact]
    public async Task AccountWithNoRecordsGetsEmptyList()
    {
        using ExportTestEnvironment environment = new();
        await environment.Context.GachaItems.Where(item => item.UserId == 1).ExecuteDeleteAsync();
        Assert.Empty(await environment.Service.GetEntriesAsync(environment.Identity, default));
    }

    [Theory]
    [InlineData("192.0.2.20", "203.0.113.1", "192.0.2.20")]
    [InlineData("127.0.0.1", "203.0.113.1", "203.0.113.1")]
    [InlineData("127.0.0.1", "203.0.113.1, 192.0.2.20", "127.0.0.1")]
    public void ForwardedIpRequiresTrustedProxyAndSingleIp(string peer, string header, string expected)
    {
        DefaultHttpContext context = new();
        context.Connection.RemoteIpAddress = IPAddress.Parse(peer);
        context.Request.Headers["X-Real-IP"] = header;
        context.Request.Headers["CF-Connecting-IP"] = "198.51.100.10";
        Assert.Equal(expected, ExportSecurity.GetClientIp(context, new GachaWebExportOptions { TrustedProxies = ["127.0.0.0/8"] }));
    }

    internal static async Task AssertExportAsync(ExportTestEnvironment environment)
    {
        var entries = await environment.Service.GetEntriesAsync(environment.Identity, default);
        Assert.Equal(new[] { "100000001", "100000002" }, entries.Select(entry => entry.Uid));
        Assert.Equal(new[] { 2, 1 }, entries.Select(entry => entry.ItemCount));
        UigfExport export = await environment.Service.ExportAsync(environment.Identity, ["100000002", "100000001", "100000001"], default);
        using JsonDocument document = JsonDocument.Parse(JsonSerializer.Serialize(export));
        JsonElement root = document.RootElement;
        Assert.Equal("v4.1", root.GetProperty("info").GetProperty("version").GetString());
        Assert.Equal("Snap Hutao Server", root.GetProperty("info").GetProperty("export_app").GetString());
        Assert.True(root.GetProperty("info").GetProperty("export_timestamp").GetInt64() > 0);
        Assert.False(string.IsNullOrWhiteSpace(root.GetProperty("info").GetProperty("export_app_version").GetString()));
        JsonElement hk4e = root.GetProperty("hk4e");
        Assert.Equal(2, hk4e.GetArrayLength());
        Assert.Equal("100000001", hk4e[0].GetProperty("uid").GetString());
        Assert.Equal(0, hk4e[0].GetProperty("timezone").GetInt32());
        Assert.Equal(2, hk4e[0].GetProperty("list").GetArrayLength());
        JsonElement item = hk4e[0].GetProperty("list")[0];
        Assert.Equal("9007199254740993", item.GetProperty("id").GetString());
        Assert.Equal("400", item.GetProperty("gacha_type").GetString());
        Assert.Equal("301", item.GetProperty("uigf_gacha_type").GetString());
        Assert.Equal("10000002", item.GetProperty("item_id").GetString());
        Assert.Equal("2025-01-01 00:30:00", item.GetProperty("time").GetString());
        // The current client parses uint/long from strings and uses timezone to construct DateTimeOffset.
        Assert.Equal(9007199254740993L, long.Parse(item.GetProperty("id").GetString()!));
        Assert.Equal(10000002U, uint.Parse(item.GetProperty("item_id").GetString()!));
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 30, 0, TimeSpan.Zero), new(DateTime.ParseExact(item.GetProperty("time").GetString()!, "yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture), TimeSpan.FromHours(hk4e[0].GetProperty("timezone").GetInt32())));
        Assert.DoesNotContain("owner@example.com", document.RootElement.GetRawText());
    }
}
