// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.GachaLog;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using System.Globalization;

namespace Snap.Hutao.Server.Service.GachaLog;

public sealed class GachaBackupService
{
    private readonly AppDbContext context;

    public GachaBackupService(AppDbContext context)
    {
        this.context = context;
    }

    public Task<List<ExportEntrySummary>> GetEntriesAsync(int userId, string? normalizedUserName, CancellationToken cancellationToken)
    {
        return QueryItems(userId, normalizedUserName)
            .GroupBy(item => item.Uid)
            .Select(group => new ExportEntrySummary { Uid = group.Key, ItemCount = group.Count() })
            .OrderBy(entry => entry.Uid)
            .ToListAsync(cancellationToken);
    }

    public async Task<UigfExport> ExportAsync(int userId, string? normalizedUserName, string[] uids, CancellationToken cancellationToken)
    {
        if (uids.Length is 0 or > 100 || uids.Any(uid => uid is null || uid.Length is < 9 or > 10 || !uid.All(character => character is >= '0' and <= '9')))
        {
            throw new WebExportException(400, ReturnCode.InvalidRequestBody, "请选择有效的原神 UID。");
        }

        string[] selected = uids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        List<EntityGachaItem> items = await QueryItems(userId, normalizedUserName)
            .Where(item => selected.Contains(item.Uid))
            .OrderBy(item => item.Uid)
            .ThenBy(item => item.Id)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (items.Select(item => item.Uid).Distinct().Count() != selected.Length)
        {
            throw new WebExportException(403, ReturnCode.InvalidQueryString, "所选 UID 不属于此账号，或记录已不存在，请刷新列表后重试。");
        }

        if (items.Any(item => item.Id <= 0 || item.ItemId <= 0 || !Enum.IsDefined(item.GachaType)
            || !Enum.IsDefined(item.QueryType) || item.QueryType == GachaConfigType.SpeicalActivityAvatar))
        {
            throw new WebExportException(422, ReturnCode.InvalidGachaLogItems, "所选记录包含无法转换为 UIGF 的数据，请联系管理员。");
        }

        return new()
        {
            Info = new()
            {
                ExportTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExportAppVersion = typeof(GachaBackupService).Assembly.GetName().Version?.ToString() ?? "1.0.0",
            },
            Entries = items.GroupBy(item => item.Uid).Select(group => new UigfExportEntry
            {
                Uid = group.Key,
                Items = group.Select(item => new UigfExportItem
                {
                    QueryType = ((int)item.QueryType).ToString(CultureInfo.InvariantCulture),
                    GachaType = ((int)item.GachaType).ToString(CultureInfo.InvariantCulture),
                    ItemId = item.ItemId.ToString(CultureInfo.InvariantCulture),
                    Time = item.Time.UtcDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    Id = item.Id.ToString(CultureInfo.InvariantCulture),
                }).ToList(),
            }).ToList(),
        };
    }

    private IQueryable<EntityGachaItem> QueryItems(int userId, string? normalizedUserName)
    {
        return context.GachaItems.AsNoTracking().Where(item => item.UserId == userId && item.User.NormalizedUserName == normalizedUserName);
    }
}
