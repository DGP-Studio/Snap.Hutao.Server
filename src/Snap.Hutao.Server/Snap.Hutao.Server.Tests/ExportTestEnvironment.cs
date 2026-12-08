// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Data.Sqlite;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.GachaLog;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Snap.Hutao.Server.Service.Turnstile;
using System.Net;

namespace Snap.Hutao.Server.Tests;

internal sealed class ExportTestEnvironment : IDisposable
{
    private readonly SqliteConnection? sqlite;

    public ExportTestEnvironment(bool mysql = false, MetadataDbContext? metadata = null)
    {
        DbContextOptionsBuilder<AppDbContext> builder = new();
        if (mysql)
        {
            string connection = Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL") ?? throw new InvalidOperationException("Set HUTAO_EXPORT_TEST_MYSQL to an isolated test server.");
            MySqlConnector.MySqlConnectionStringBuilder connectionBuilder = new(connection)
            {
                Database = "hutao_export_test_" + Guid.NewGuid().ToString("N"),
            };
            builder.UseMySql(connectionBuilder.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0)));
        }
        else
        {
            sqlite = new("Data Source=:memory:");
            sqlite.Open();
            builder.UseSqlite(sqlite);
        }

        Context = new(builder.Options);
        Context.Database.EnsureCreated();
        Context.Users.AddRange(
            new HutaoUser { Id = 1, UserName = "owner@example.com", NormalizedUserName = "OWNER@EXAMPLE.COM", GachaLogExpireAt = 0 },
            new HutaoUser { Id = 2, UserName = "other@example.com", NormalizedUserName = "OTHER@EXAMPLE.COM" });
        Context.GachaItems.AddRange(
            Item(1, "100000001", 9007199254740993, GachaConfigType.SpeicalActivityAvatar),
            Item(1, "100000001", 9007199254740995),
            Item(1, "100000002", 9007199254740994),
            Item(2, "100000003", 9007199254740996));
        Context.InvalidGachaUids.Add(new() { Uid = "100000002" });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();
        Settings = new(Context, Options, DataProtection);
        Service = new(Context, new UpperInvariantLookupNormalizer(), Store, Mailer, new(new HttpClient(Handler), Settings), Options, metadata);
    }

    public AppDbContext Context { get; }

    public IDataProtectionProvider DataProtection { get; } = new EphemeralDataProtectionProvider();

    public TurnstileSettingsService Settings { get; }

    public AppOptions Options { get; } = new()
    {
        GachaWebExport = new() { Enabled = true, SiteKey = "test-site", SecretKey = "test-secret", AllowedHostnames = ["export.example.com"] },
    };

    public MemoryExportStore Store { get; } = new();

    public TestExportMailer Mailer { get; } = new();

    public TestTurnstileHandler Handler { get; } = new();

    public GachaWebExportService Service { get; }

    public ExportIdentity Identity { get; } = new(1, "OWNER@EXAMPLE.COM");

    public void Dispose()
    {
        if (sqlite is null)
        {
            // This context only ever uses the unique hutao_export_test_ database created above.
            Context.Database.EnsureDeleted();
        }

        Context.Dispose();
        sqlite?.Dispose();
    }

    private static EntityGachaItem Item(int userId, string uid, long id, GachaConfigType type = GachaConfigType.ActivityAvatar)
    {
        return new()
        {
            UserId = userId, Uid = uid, Id = id, ItemId = 10000002, GachaType = type, QueryType = GachaConfigType.ActivityAvatar,
            Time = new DateTimeOffset(2025, 1, 1, 8, 30, 0, TimeSpan.FromHours(8)),
        };
    }
}

internal sealed class MemoryExportStore : IExportVerificationStore
{
    private readonly Dictionary<string, (string Hash, ExportIdentity? Identity, bool Ready)> challenges = new();
    private readonly Dictionary<string, ExportIdentity> sessions = new();

    public int RetryAfter { get; set; }

    public bool Canceled { get; private set; }

    public Task<int> ReserveSendAsync(string normalizedEmail, string ip, string requestId, string codeHash, ExportIdentity? identity)
    {
        challenges[requestId] = (codeHash, identity, false);
        return Task.FromResult(RetryAfter);
    }

    public Task ActivateCodeAsync(string requestId)
    {
        var challenge = challenges[requestId];
        challenges[requestId] = (challenge.Hash, challenge.Identity, true);
        return Task.CompletedTask;
    }

    public Task CancelCodeAsync(string requestId)
    {
        Canceled = true;
        challenges.Remove(requestId);
        return Task.CompletedTask;
    }

    public Task<ExportIdentity?> ConsumeCodeAsync(string requestId, string codeHash, string ip)
    {
        if (!challenges.TryGetValue(requestId, out var challenge) || !challenge.Ready || challenge.Hash != codeHash) return Task.FromResult<ExportIdentity?>(null);
        challenges.Remove(requestId);
        return Task.FromResult(challenge.Identity);
    }

    public Task SaveSessionAsync(string tokenHash, ExportIdentity identity)
    {
        sessions[tokenHash] = identity;
        return Task.CompletedTask;
    }

    public Task<ExportIdentity?> GetSessionAsync(string tokenHash) => Task.FromResult(sessions.GetValueOrDefault(tokenHash));

    public Task DeleteSessionAsync(string tokenHash)
    {
        sessions.Remove(tokenHash);
        return Task.CompletedTask;
    }
}

internal sealed class TestExportMailer : IGachaExportMailer
{
    public string? Code { get; private set; }

    public string? Address { get; private set; }

    public bool Fail { get; set; }

    public Task SendGachaExportVerifyCodeAsync(string emailAddress, string code)
    {
        if (Fail) throw new HttpRequestException("Synthetic mail failure");
        Address = emailAddress;
        Code = code;
        return Task.CompletedTask;
    }
}

internal sealed class TestTurnstileHandler : HttpMessageHandler
{
    public string Payload { get; set; } = """{"success":true,"hostname":"export.example.com","action":"gacha_export"}""";

    public int Calls { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Calls++;
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(Payload) });
    }
}
