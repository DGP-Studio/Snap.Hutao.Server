// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

#if HUTAO_CLIENT_SOURCE
using Microsoft.Extensions.DependencyInjection;
using Snap.Hutao.Core.Text.Json;
using Snap.Hutao.Model.Entity;
using Snap.Hutao.Model.InterChange.GachaLog;
using Snap.Hutao.Service.GachaLog;
using Snap.Hutao.Service.UIGF;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class ClientCompatibilityTests
{
    [Fact]
    public async Task CurrentClientParsesAndImportsExportThroughItsActualVersionDispatcher()
    {
        using ExportTestEnvironment environment = new();
        var export = await environment.Service.ExportAsync(environment.Identity, ["100000001", "100000002"], default);
        UIGF parsed = JsonSerializer.Deserialize<UIGF>(JsonSerializer.Serialize(export), JsonOptions.Default)!;
        Assert.Equal("v4.1", parsed.Info.Version);
        Assert.Equal(2, parsed.Hk4e.Length);
        ClientTestRepository repository = new();
        ServiceCollection services = new();
        services.AddSingleton<IGachaLogRepository>(repository);
        services.AddSingleton<ITaskContext, ClientTestTaskContext>();
        services.AddKeyedSingleton<IUIGFImportService, ClientTestImporter>(UIGFVersion.UIGF41);
        using ServiceProvider provider = services.BuildServiceProvider();
        UIGFService client = new(provider);
        await client.ImportAsync(new() { UIGF = parsed, GachaArchiveUids = [100000001, 100000002] });
        Assert.Equal(2, repository.Archives.Count);
        Assert.Equal(3, repository.Items.Count);
        GachaItem special = Assert.Single(repository.Items, item => item.Id == 9007199254740993);
        Assert.Equal(400, (int)special.GachaType);
        Assert.Equal(301, (int)special.QueryType);
        Assert.Equal(10000002U, special.ItemId);
        Assert.Equal(new DateTimeOffset(2025, 1, 1, 0, 30, 0, TimeSpan.Zero), special.Time);
    }
}

internal sealed class ClientTestImporter(IServiceProvider provider) : AbstractUIGF40ImportService(provider);

internal sealed class ClientTestTaskContext : ITaskContext
{
    public ValueTask SwitchToBackgroundAsync() => ValueTask.CompletedTask;
}

internal sealed class ClientTestRepository : IGachaLogRepository
{
    public List<GachaArchive> Archives { get; } = [];
    public List<GachaItem> Items { get; } = [];
    public GachaArchive? GetGachaArchiveByUid(string uid) => Archives.SingleOrDefault(archive => archive.Uid == uid);
    public void AddGachaArchive(GachaArchive archive) { archive.InnerId = Guid.NewGuid(); Archives.Add(archive); }
    public long GetOldestGachaItemIdByArchiveIdAndQueryType(Guid archive, Snap.Hutao.Web.Hoyolab.Hk4e.Event.GachaInfo.GachaType type) => long.MaxValue;
    public void AddGachaItemRange(List<GachaItem> items) => Items.AddRange(items);
}
#endif
