// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.AbyssBackup;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.AbyssBackup;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Response;
using System.Data;

namespace Snap.Hutao.Server.Service.AbyssBackup;

public sealed class AbyssBackupService
{
    private const int SlotLimit = 5;
    private readonly AppDbContext db;

    public AbyssBackupService(AppDbContext db)
    {
        this.db = db;
    }

    private DbSet<AbyssArchive> Archives { get => db.Set<AbyssArchive>(); }

    private DbSet<AbyssRecord> Records { get => db.Set<AbyssRecord>(); }

    private IsolationLevel ReadIsolation { get => db.Database.IsMySql() ? IsolationLevel.RepeatableRead : IsolationLevel.Serializable; }

    public async Task<AbyssEntries> EntriesAsync(int userId, CancellationToken token)
    {
        using var transaction = await db.Database.BeginTransactionAsync(ReadIsolation, token).ConfigureAwait(false);
        Guid? createRevision = await GetCreateRevisionAsync(userId, token).ConfigureAwait(false);
        List<AbyssArchive> archives = await Archives.AsNoTracking().Where(a => a.UserId == userId).OrderBy(a => a.Uid).ToListAsync(token).ConfigureAwait(false);
        long[] ids = archives.Select(a => a.Id).ToArray();
        var counts = await Records.Where(r => ids.Contains(r.ArchiveId))
            .GroupBy(r => new { r.ArchiveId, r.Kind })
            .Select(g => new { g.Key.ArchiveId, g.Key.Kind, Count = g.Count() }).ToListAsync(token).ConfigureAwait(false);
        await transaction.CommitAsync(token).ConfigureAwait(false);
        return new()
        {
            RemainingSlots = SlotLimit - archives.Count,
            CreateRevision = createRevision,
            Archives = archives.Select(a => Entry(a, counts.Where(r => r.ArchiveId == a.Id).Select(r => (r.Kind, r.Count)))).ToList(),
        };
    }

    public async Task<AbyssManifest> ManifestAsync(int userId, string uid, CancellationToken token)
    {
        ValidateUid(uid);
        using var transaction = await db.Database.BeginTransactionAsync(ReadIsolation, token).ConfigureAwait(false);
        AbyssArchive archive = await FindAsync(userId, uid, token).ConfigureAwait(false);
        var records = await Records.Where(r => r.ArchiveId == archive.Id)
            .Select(r => new { r.Kind, r.ScheduleId, r.ContentHash, r.Revision, r.UpdatedAt })
            .ToListAsync(token).ConfigureAwait(false);
        await transaction.CommitAsync(token).ConfigureAwait(false);
        return new()
        {
            Archive = Entry(archive, records.GroupBy(r => r.Kind).Select(g => (g.Key, g.Count()))),
            Items = records.OrderBy(r => r.Kind).ThenByDescending(r => r.ScheduleId).Select(r => new AbyssMetadata
            {
                Kind = r.Kind, ScheduleId = r.ScheduleId, ContentHash = Convert.ToHexStringLower(r.ContentHash),
                Revision = r.Revision, UpdatedAt = DateTime.SpecifyKind(r.UpdatedAt, DateTimeKind.Utc),
            }).ToList(),
        };
    }

    public async Task<List<AbyssRetrievedItem>> RetrieveAsync(int userId, AbyssRetrieve request, CancellationToken token)
    {
        ValidateKeys(request.Uid, request.Items);
        using var transaction = await db.Database.BeginTransactionAsync(ReadIsolation, token).ConfigureAwait(false);
        AbyssArchive archive = await FindAsync(userId, request.Uid, token).ConfigureAwait(false);
        Dictionary<(AbyssKind, uint), AbyssRecord> found = [];
        foreach (var group in request.Items.GroupBy(item => item.Kind))
        {
            uint[] ids = group.Select(item => item.ScheduleId).ToArray();
            AbyssKind kind = group.Key;
            var query = Records.AsNoTrackingWithIdentityResolution().AsSplitQuery()
                .Where(r => r.ArchiveId == archive.Id && r.Kind == kind && ids.Contains(r.ScheduleId)).Include(r => r.Extensions);
            List<AbyssRecord> records = await WithDetails(query, kind).ToListAsync(token).ConfigureAwait(false);
            if (records.Count != ids.Length)
            {
                throw new AbyssBackupException(ReturnCode.AbyssBackupMissing);
            }

            foreach (AbyssRecord record in records)
            {
                found.Add((kind, record.ScheduleId), record);
            }
        }

        await transaction.CommitAsync(token).ConfigureAwait(false);
        return request.Items.Select(key =>
        {
            AbyssRecord record = found[(key.Kind, key.ScheduleId)];
            return new AbyssRetrievedItem
            {
                Kind = record.Kind,
                ScheduleId = record.ScheduleId,
                Revision = record.Revision,
                UpdatedAt = DateTime.SpecifyKind(record.UpdatedAt, DateTimeKind.Utc),
                ContentHash = Convert.ToHexStringLower(record.ContentHash),
                Payload = AbyssPayload.Restore(record),
            };
        }).ToList();
    }

    public async Task<AbyssUploadResponse> UploadAsync(int userId, AbyssUpload request, CancellationToken token)
    {
        ValidateKeys(request.Uid, request.Items);
        List<AbyssRecord> parsed;
        try
        {
            parsed = request.Items.Select(AbyssPayload.Parse).ToList();
        }
        catch (Exception ex) when (ex is JsonException or OverflowException or FormatException)
        {
            throw new AbyssBackupException(ReturnCode.InvalidAbyssBackup);
        }

        using var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        await LockAndCheckAsync(userId, token).ConfigureAwait(false);
        AbyssArchive? archive = await Archives.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId && a.Uid == request.Uid, token).ConfigureAwait(false);
        Dictionary<(AbyssKind, uint), AbyssRecord> existing = [];
        if (archive is not null)
        {
            uint[] ids = parsed.Select(r => r.ScheduleId).ToArray();
            AbyssKind[] kinds = parsed.Select(r => r.Kind).Distinct().ToArray();
            existing = await Records.AsNoTracking().Where(r => r.ArchiveId == archive.Id && kinds.Contains(r.Kind) && ids.Contains(r.ScheduleId))
                .Select(r => new AbyssRecord
                {
                    Id = r.Id, Kind = r.Kind, ScheduleId = r.ScheduleId, ContentHash = r.ContentHash, Revision = r.Revision,
                    CreatedAt = r.CreatedAt, UpdatedAt = r.UpdatedAt, SchemaVersion = r.SchemaVersion,
                    Spiral = r.Spiral == null ? null : new SpiralSummary
                    {
                        TotalBattleTimes = r.Spiral.TotalBattleTimes, TotalStar = r.Spiral.TotalStar, TotalWinTimes = r.Spiral.TotalWinTimes,
                    },
                })
                .ToDictionaryAsync(r => (r.Kind, r.ScheduleId), token).ConfigureAwait(false);
        }

        // Read under the account lock. Existing records have their own revisions.
        Guid? createRevision = request.Items.Any(i => i.ExpectedRevision is null)
            ? await GetCreateRevisionAsync(userId, token).ConfigureAwait(false)
            : null;
        List<AbyssRecord> changes = [];
        List<long> replace = [];
        List<AbyssUploadResult> results = [];
        DateTime now = DateTimeOffset.FromUnixTimeMilliseconds(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()).UtcDateTime;
        for (int i = 0; i < parsed.Count; i++)
        {
            AbyssRecord incoming = parsed[i];
            AbyssUploadItem item = request.Items[i];
            existing.TryGetValue((incoming.Kind, incoming.ScheduleId), out AbyssRecord? saved);
            if (saved is not null && saved.SchemaVersion != incoming.SchemaVersion)
            {
                throw new AbyssBackupException(ReturnCode.AbyssBackupUnavailable);
            }

            if (saved is not null && incoming.ContentHash.AsSpan().SequenceEqual(saved.ContentHash))
            {
                results.Add(Result(item, saved, "Unchanged"));
                continue;
            }

            if (saved?.Revision != item.ExpectedRevision)
            {
                results.Add(Result(item, saved, "Conflict", saved is null ? "Deleted" : "Revision"));
                continue;
            }

            if (saved is null && request.CreateRevision != createRevision)
            {
                results.Add(Result(item, null, "Conflict", "CreateRevisionChanged"));
                continue;
            }

            if (!item.ConfirmOverwrite && incoming.Spiral is { TotalBattleTimes: 0, TotalStar: 0 } &&
                saved?.Spiral is { TotalBattleTimes: > 0 } or { TotalStar: > 0 } or { TotalWinTimes: > 0 })
            {
                results.Add(Result(item, saved, "Conflict", "EmptySpiral"));
                continue;
            }

            if (saved is not null)
            {
                replace.Add(saved.Id);
            }

            incoming.CreatedAt = saved?.CreatedAt ?? now;
            incoming.UpdatedAt = now;
            incoming.Revision = Guid.NewGuid();
            changes.Add(incoming);
            results.Add(Result(item, incoming, saved is null ? "Created" : "Updated"));
        }

        if (changes.Count > 0)
        {
            if (archive is null)
            {
                if (await Archives.CountAsync(a => a.UserId == userId, token).ConfigureAwait(false) >= SlotLimit)
                {
                    throw new AbyssBackupException(ReturnCode.TooManyAbyssUids);
                }

                archive = new() { UserId = userId, Uid = request.Uid, Region = Region(request.Uid), CreatedAt = now };
            }

            await TouchArchiveAsync(archive, changes.Select(r => r.Kind), now, token).ConfigureAwait(false);
            if (replace.Count > 0)
            {
                await Records.Where(r => r.ArchiveId == archive.Id && replace.Contains(r.Id)).ExecuteDeleteAsync(token).ConfigureAwait(false);
            }

            foreach (AbyssRecord change in changes)
            {
                change.ArchiveId = archive.Id;
            }

            Records.AddRange(changes);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
        }

        await transaction.CommitAsync(token).ConfigureAwait(false);
        return new() { Items = results };
    }

    public async Task<int> DeleteAsync(int userId, AbyssDelete request, CancellationToken token)
    {
        ValidateUid(request.Uid);
        bool valid = request.Scope switch
        {
            AbyssDeleteScope.Schedule => request.Kind is not null && request.ScheduleId > 0,
            AbyssDeleteScope.Kind => request.Kind is not null && request.ScheduleId is null,
            AbyssDeleteScope.Archive => request.Kind is null && request.ScheduleId is null,
            _ => false,
        };
        if (!valid || request.ExpectedRevision == Guid.Empty || (request.Kind is AbyssKind kind && !Enum.IsDefined(kind)))
        {
            throw new AbyssBackupException(ReturnCode.InvalidAbyssBackup);
        }

        using var transaction = await db.Database.BeginTransactionAsync(token).ConfigureAwait(false);
        await LockAndCheckAsync(userId, token).ConfigureAwait(false);
        AbyssArchive archive = await FindAsync(userId, request.Uid, token).ConfigureAwait(false);
        IQueryable<AbyssRecord> target = Records.Where(r => r.ArchiveId == archive.Id);
        if (request.Kind.HasValue)
        {
            target = target.Where(r => r.Kind == request.Kind.Value);
        }

        if (request.ScheduleId.HasValue)
        {
            target = target.Where(r => r.ScheduleId == request.ScheduleId.Value);
        }

        int count = await target.CountAsync(token).ConfigureAwait(false);
        if (request.Scope != AbyssDeleteScope.Archive && count == 0)
        {
            throw new AbyssBackupException(ReturnCode.AbyssBackupMissing);
        }

        Guid current = request.Scope switch
        {
            AbyssDeleteScope.Schedule => await target.Select(r => r.Revision).SingleAsync(token).ConfigureAwait(false),
            AbyssDeleteScope.Kind => archive.GetRevision(request.Kind!.Value),
            _ => archive.Revision,
        };
        if (request.ExpectedRevision != current)
        {
            throw new AbyssBackupException(ReturnCode.AbyssBackupConflict);
        }

        if (request.Scope == AbyssDeleteScope.Archive)
        {
            await Archives.Where(a => a.UserId == userId && a.Id == archive.Id).ExecuteDeleteAsync(token).ConfigureAwait(false);
        }
        else
        {
            await target.ExecuteDeleteAsync(token).ConfigureAwait(false);
            await TouchArchiveAsync(archive, [request.Kind!.Value], DateTime.UtcNow, token).ConfigureAwait(false);
        }

        // The revision must survive the last UID. Retrying an unacknowledged first
        // upload after a delete must never silently recreate the record.
        Guid next = Guid.NewGuid();
        int updated = await db.Set<AbyssCreateRevision>().Where(r => r.UserId == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.Revision, next), token).ConfigureAwait(false);
        if (updated == 0)
        {
            db.Add(new AbyssCreateRevision { UserId = userId, Revision = next });
            await db.SaveChangesAsync(token).ConfigureAwait(false);
        }

        await transaction.CommitAsync(token).ConfigureAwait(false);
        return count;
    }

    private static IQueryable<AbyssRecord> WithDetails(IQueryable<AbyssRecord> query, AbyssKind kind)
    {
        return kind switch
        {
            AbyssKind.SpiralAbyss => query
                .Include(r => r.Spiral!.Rankings)
                .Include(r => r.Spiral!.Floors).ThenInclude(f => f.Disorders)
                .Include(r => r.Spiral!.Floors).ThenInclude(f => f.Chambers).ThenInclude(c => c.Enemies)
                .Include(r => r.Spiral!.Floors).ThenInclude(f => f.Chambers).ThenInclude(c => c.Battles).ThenInclude(b => b.Battle.Avatars),
            AbyssKind.RoleCombat => query
                .Include(r => r.Theater!.Stats).ThenInclude(s => s.Medals)
                .Include(r => r.Theater!.Reserves)
                .Include(r => r.Theater!.AvatarStats)
                .Include(r => r.Theater!.Rounds).ThenInclude(r => r.Battle.Avatars)
                .Include(r => r.Theater!.Rounds).ThenInclude(r => r.Enemies)
                .Include(r => r.Theater!.Rounds).ThenInclude(r => r.Buffs).ThenInclude(b => b.Card)
                .Include(r => r.Theater!.Rounds).ThenInclude(r => r.Splendours).ThenInclude(s => s.Effects).ThenInclude(e => e.Effect.Links),
            AbyssKind.HardChallenge => query
                .Include(r => r.Hard!.Blings)
                .Include(r => r.Hard!.Modes).ThenInclude(m => m.Challenges).ThenInclude(c => c.Battle.Avatars)
                .Include(r => r.Hard!.Modes).ThenInclude(m => m.Challenges).ThenInclude(c => c.BestAvatars)
                .Include(r => r.Hard!.Modes).ThenInclude(m => m.Challenges).ThenInclude(c => c.Monster.Tags)
                .Include(r => r.Hard!.Modes).ThenInclude(m => m.Challenges).ThenInclude(c => c.Monster.Descriptions),
            _ => throw new AbyssBackupException(ReturnCode.InvalidAbyssBackup),
        };
    }

    private static AbyssUploadResult Result(AbyssKey item, AbyssRecord? record, string status, string? reason = null)
    {
        return new()
        {
            Kind = item.Kind,
            ScheduleId = item.ScheduleId,
            Revision = record?.Revision,
            UpdatedAt = record is null ? null : DateTime.SpecifyKind(record.UpdatedAt, DateTimeKind.Utc),
            ContentHash = record is null ? null : Convert.ToHexStringLower(record.ContentHash),
            Status = status,
            Reason = reason,
        };
    }

    private static AbyssEntry Entry(AbyssArchive archive, IEnumerable<(AbyssKind Kind, int Count)> counts)
    {
        return new()
        {
            Uid = archive.Uid,
            Revision = archive.Revision,
            UpdatedAt = DateTime.SpecifyKind(archive.UpdatedAt, DateTimeKind.Utc),
            Kinds = counts.OrderBy(c => c.Kind).Select(c => new AbyssKindEntry
            {
                Kind = c.Kind, Count = c.Count, Revision = archive.GetRevision(c.Kind),
            }).ToList(),
        };
    }

    private static void ValidateKeys(string uid, IReadOnlyList<AbyssKey>? items)
    {
        ValidateUid(uid);
        HashSet<(AbyssKind, uint)> keys = [];
        if (items is not { Count: >= 1 and <= 20 } ||
            items.Any(item => item is null || item.ScheduleId == 0 || !Enum.IsDefined(item.Kind) || !keys.Add((item.Kind, item.ScheduleId))))
        {
            throw new AbyssBackupException(ReturnCode.InvalidAbyssBackup);
        }
    }

    private static void ValidateUid(string? uid)
    {
        if (uid is not { Length: 9 or 10 } || (uid.Length == 10 && uid[0] != '1') || uid[^9] == '0' || !uid.All(char.IsAsciiDigit))
        {
            throw new AbyssBackupException(ReturnCode.InvalidAbyssBackup);
        }
    }

    private static byte Region(string uid)
    {
        // Same region grouping as Snap.Hutao's Region.UnsafeFromUidString.
        return uid[^9] <= '4' ? (byte)1 : (byte)(uid[^9] - '0');
    }

    private Task<Guid?> GetCreateRevisionAsync(int userId, CancellationToken token)
    {
        return db.Set<AbyssCreateRevision>().Where(r => r.UserId == userId)
            .Select(r => (Guid?)r.Revision).SingleOrDefaultAsync(token);
    }

    private async Task<AbyssArchive> FindAsync(int userId, string uid, CancellationToken token)
    {
        return await Archives.AsNoTracking().SingleOrDefaultAsync(a => a.UserId == userId && a.Uid == uid, token).ConfigureAwait(false)
            ?? throw new AbyssBackupException(ReturnCode.AbyssBackupMissing);
    }

    // All callers hold the account lock and have read the archive within the same transaction.
    private async Task TouchArchiveAsync(AbyssArchive archive, IEnumerable<AbyssKind> kinds, DateTime now, CancellationToken token)
    {
        archive.Touch(kinds, now);
        if (archive.Id == 0)
        {
            Archives.Add(archive);
            await db.SaveChangesAsync(token).ConfigureAwait(false);
            return;
        }

        await Archives.Where(a => a.UserId == archive.UserId && a.Id == archive.Id)
            .ExecuteUpdateAsync(setters => setters
                .SetProperty(a => a.SpiralRevision, archive.SpiralRevision)
                .SetProperty(a => a.TheaterRevision, archive.TheaterRevision)
                .SetProperty(a => a.HardRevision, archive.HardRevision)
                .SetProperty(a => a.Revision, archive.Revision)
                .SetProperty(a => a.UpdatedAt, now), token)
            .ConfigureAwait(false);
    }

    private async Task LockAndCheckAsync(int userId, CancellationToken token)
    {
        await db.LockAccountAsync(userId, token).ConfigureAwait(false);
        HutaoUser? user = await db.Users.AsNoTracking().SingleOrDefaultAsync(u => u.Id == userId, token).ConfigureAwait(false);
        if (user is null || !ValidateGachaLogPermission.CanUpload(user))
        {
            throw new AbyssBackupException(ReturnCode.GachaLogServiceNotAllowed);
        }
    }
}
