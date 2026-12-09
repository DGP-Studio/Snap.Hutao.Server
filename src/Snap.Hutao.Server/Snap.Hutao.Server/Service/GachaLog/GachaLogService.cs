// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Storage;
using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.GachaLog;
using Snap.Hutao.Server.Model.GachaLog;
using Snap.Hutao.Server.Model.Metadata;
using System.Runtime.InteropServices;

namespace Snap.Hutao.Server.Service.GachaLog;

// Scoped
public sealed class GachaLogService
{
    private const int UidPerUserLimit = 5;

    private readonly AppDbContext appDbContext;
    private readonly IMemoryCache memoryCache;

    public GachaLogService(AppDbContext appDbContext, IMemoryCache memoryCache)
    {
        this.appDbContext = appDbContext;
        this.memoryCache = memoryCache;
    }

    public async ValueTask<List<GachaEntry>> GetGachaEntriesForUserAsync(int userId)
    {
        List<GachaEntry> entries = await QueryBackups(appDbContext, userId)
            .GroupBy(item => item.Uid)
            .Select(grouping => new GachaEntry()
            {
                Uid = grouping.Key,
                ItemCount = grouping.AsQueryable().Count(),
            })
            .ToListAsync()
            .ConfigureAwait(false);

        List<string> uids = entries.SelectList(entries => entries.Uid);

        HashSet<string> excludedUids = appDbContext.InvalidGachaUids
            .AsNoTracking()
            .Where(uid => uids.Contains(uid.Uid))
            .Select(uid => uid.Uid)
            .AsEnumerable()
            .ToHashSet();

        foreach (GachaEntry entry in entries)
        {
            entry.Excluded = excludedUids.Contains(entry.Uid);
        }

        return entries;
    }

    public async ValueTask<EndIds> GetNewestEndIdsAsync(int userId, string uid)
    {
        // This upload cursor tracks records already written by the legacy client.
        EndIds endIds = [];
        foreach (GachaConfigType type in EndIds.QueryTypes)
        {
            EntityGachaItem? item = await appDbContext.GachaItems
                .AsNoTracking()
                .Where(i => i.UserId == userId)
                .Where(i => i.Uid == uid)
                .Where(i => i.QueryType == type)
                .OrderByDescending(i => i.Id)
                .FirstOrDefaultAsync();

            endIds.Add(type, item?.Id ?? 0L);
        }

        return endIds;
    }

    public ValueTask<List<SimpleGachaItem>> GetGachaItemsEarlyThanEndIdsAsync(int userId, UidAndEndIds uidAndEndIds)
    {
        return GetGachaItemsEarlyThanEndIdsAsync(userId, uidAndEndIds.Uid, uidAndEndIds.EndIds);
    }

    public async ValueTask<List<SimpleGachaItem>> GetGachaItemsEarlyThanEndIdsAsync(int userId, string uid, EndIds endIds)
    {
        List<SimpleGachaItem> gachaItems = [];

        foreach ((GachaConfigType configType, long exactEndId) in endIds.EnumerateAsNewest())
        {
            List<GachaBackupItem> items = await QueryBackups(appDbContext, userId)
                .Where(i => i.Uid == uid)
                .Where(i => i.QueryType == configType)
                .Where(i => i.Id < exactEndId)
                .ToListAsync()
                .ConfigureAwait(false);

            AppendEntitiesToModels(items, gachaItems);
        }

        return gachaItems;
    }

    public async ValueTask<List<SimpleGachaItem>> GetLimitedGachaItemsEarlyThanEndIdsAsync(int userId, string uid, GachaConfigType configType, long exactEndId, int limit)
    {
        List<SimpleGachaItem> gachaItems = [];

        List<GachaBackupItem> items = await QueryBackups(appDbContext, userId)
            .OrderByDescending(i => i.Id)
            .Where(i => i.Uid == uid)
            .Where(i => i.QueryType == configType)
            .Where(i => i.Id < exactEndId)
            .Take(limit)
            .ToListAsync()
            .ConfigureAwait(false);

        AppendEntitiesToModels(items, gachaItems);

        return gachaItems;
    }

    public ValueTask<GachaLogSaveResult> SaveGachaItemsAsync(int userId, UidAndItems uidAndItems)
    {
        return SaveGachaItemsAsync(userId, uidAndItems.Uid, uidAndItems.Items);
    }

    public async ValueTask<GachaLogSaveResult> SaveGachaItemsAsync(int userId, string uid, List<SimpleGachaItem> gachaItems)
    {
        using IDbContextTransaction transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(userId).ConfigureAwait(false);

        if (!await HasBackupSlotAsync(userId, uid).ConfigureAwait(false))
        {
            return new(GachaLogSaveResultKind.UidPerUserLimitExceeded);
        }

        if (!ValidateGachaItems(gachaItems))
        {
            return new(GachaLogSaveResultKind.InvalidGachaItemDetected);
        }

        try
        {
            List<EntityGachaItem> entities = [];
            AppendModelsToEntities(gachaItems, entities, userId, uid);
            int count = await appDbContext.GachaItems.AddRangeAndSaveAsync(entities).ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);
            return new(GachaLogSaveResultKind.Ok, count);
        }
        catch
        {
            return new(GachaLogSaveResultKind.DatebaseOperationFailed);
        }
    }

    public async ValueTask<int> DeleteGachaItemsAsync(int userId, string uid, bool clearStatisticsExclusion = true)
    {
        using IDbContextTransaction transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(userId).ConfigureAwait(false);

        IQueryable<EntityGachaItem> legacy = appDbContext.GachaItems.Where(item => item.UserId == userId && item.Uid == uid);
        bool hadTrustedRecords = clearStatisticsExclusion && await legacy.AnyAsync(item => item.IsTrusted).ConfigureAwait(false);
        int count = await QueryBackups(appDbContext, userId).CountAsync(item => item.Uid == uid).ConfigureAwait(false);
        await legacy.ExecuteDeleteAsync().ConfigureAwait(false);
        await appDbContext.DesktopGachaItems.Where(item => item.UserId == userId && item.Uid == uid)
            .ExecuteDeleteAsync().ConfigureAwait(false);
        if (hadTrustedRecords)
        {
            await appDbContext.InvalidGachaUids.Where(u => u.Uid == uid).ExecuteDeleteAsync().ConfigureAwait(false);
        }

        await transaction.CommitAsync().ConfigureAwait(false);
        return count;
    }

    public T? GetGachaLogStatistics<T>(string name)
        where T : class
    {
        if (memoryCache.TryGetValue(name, out object? data))
        {
            return (T)data!;
        }

        GachaStatistics? statistics = appDbContext.GachaStatistics.SingleOrDefault(s => s.Name == name);

        if (statistics == null)
        {
            return null;
        }

        T? tdata = JsonSerializer.Deserialize<T>(statistics.Data);
        return memoryCache.Set(name, tdata);
    }

    internal static IQueryable<GachaBackupItem> QueryBackups(AppDbContext database, int userId)
    {
        IQueryable<EntityGachaItem> legacy = database.GachaItems.AsNoTracking().Where(item => item.UserId == userId);
        IQueryable<DesktopGachaItem> desktop = database.DesktopGachaItems.AsNoTracking()
            .Where(item => item.UserId == userId && !legacy.Any(saved => saved.Uid == item.Uid && saved.Id == item.Id));

        return legacy.Select(item => new GachaBackupItem
        {
            Uid = item.Uid, Id = item.Id, GachaType = item.GachaType, QueryType = item.QueryType, ItemId = item.ItemId, Time = item.Time,
        }).Concat(desktop.Select(item => new GachaBackupItem
        {
            Uid = item.Uid, Id = item.Id, GachaType = item.GachaType, QueryType = item.QueryType, ItemId = item.ItemId, Time = item.Time,
        }));
    }

    internal async Task<GachaLogSaveResult> SaveDesktopGachaItemsAsync(int userId, UidAndItems request, CancellationToken cancellationToken)
    {
        using IDbContextTransaction transaction = await appDbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await appDbContext.LockAccountAsync(userId).ConfigureAwait(false);

        if (!await HasBackupSlotAsync(userId, request.Uid, cancellationToken).ConfigureAwait(false))
        {
            return new(GachaLogSaveResultKind.UidPerUserLimitExceeded);
        }

        // A retry may include records already committed by this account. Preserve the stored records.
        List<long> ids = request.Items.Select(item => item.Id).Distinct().ToList();
        List<long> existing = await QueryBackups(appDbContext, userId)
            .Where(item => item.Uid == request.Uid && ids.Contains(item.Id))
            .Select(item => item.Id)
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        HashSet<long> seen = existing.ToHashSet();
        appDbContext.DesktopGachaItems.AddRange(request.Items.Where(item => seen.Add(item.Id)).Select(item => new DesktopGachaItem
        {
            UserId = userId, Uid = request.Uid, Id = item.Id, GachaType = item.GachaType, QueryType = item.QueryType, ItemId = item.ItemId, Time = item.Time,
        }));

        try
        {
            int count = await appDbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return new(GachaLogSaveResultKind.Ok, count);
        }
        catch (DbUpdateException)
        {
            return new(GachaLogSaveResultKind.DatebaseOperationFailed);
        }
    }

    private static void AppendEntitiesToModels(List<GachaBackupItem> entities, List<SimpleGachaItem> models)
    {
        foreach (ref readonly GachaBackupItem item in CollectionsMarshal.AsSpan(entities))
        {
            SimpleGachaItem simple = new()
            {
                GachaType = item.GachaType,
                QueryType = item.QueryType,
                ItemId = item.ItemId,
                Time = item.Time,
                Id = item.Id,
            };

            models.Add(simple);
        }
    }

    private static void AppendModelsToEntities(List<SimpleGachaItem> models, List<EntityGachaItem> entites, int userId, string uid)
    {
        foreach (ref SimpleGachaItem item in CollectionsMarshal.AsSpan(models))
        {
            EntityGachaItem entity = new()
            {
                UserId = userId,
                Uid = uid,
                Id = item.Id,
                IsTrusted = true,
                GachaType = item.GachaType,
                QueryType = item.QueryType,
                ItemId = item.ItemId,
                Time = item.Time,
            };

            entites.Add(entity);
        }
    }

    private static bool ValidateGachaItems(List<SimpleGachaItem> items)
    {
        foreach (ref readonly SimpleGachaItem item in CollectionsMarshal.AsSpan(items))
        {
            if (item.Id == 0 || item.ItemId == 0)
            {
                return false;
            }
        }

        return true;
    }

    private async Task<bool> HasBackupSlotAsync(int userId, string uid, CancellationToken cancellationToken = default)
    {
        int otherUids = await appDbContext.GachaItems.Where(item => item.UserId == userId && item.Uid != uid).Select(item => item.Uid)
            .Union(appDbContext.DesktopGachaItems.Where(item => item.UserId == userId && item.Uid != uid).Select(item => item.Uid))
            .CountAsync(cancellationToken).ConfigureAwait(false);
        return otherUids < UidPerUserLimit;
    }
}
