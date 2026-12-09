// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.GachaLog;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Metadata;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Turnstile;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public sealed class GachaWebExportService
{
    private const int RecordsPageSize = 1000;
    private readonly AppDbContext context;
    private readonly MetadataDbContext? metadata;
    private readonly ILookupNormalizer normalizer;
    private readonly IExportVerificationStore store;
    private readonly IGachaExportMailer mailer;
    private readonly TurnstileService turnstile;
    private readonly AppOptions options;

    public GachaWebExportService(AppDbContext context, ILookupNormalizer normalizer, IExportVerificationStore store, IGachaExportMailer mailer, TurnstileService turnstile, AppOptions options, MetadataDbContext? metadata = null)
    {
        this.context = context;
        this.metadata = metadata;
        this.normalizer = normalizer;
        this.store = store;
        this.mailer = mailer;
        this.turnstile = turnstile;
        this.options = options;
    }

    public static bool IsValidUid(string? uid)
    {
        return uid is { Length: 9 or 10 } && uid.All(character => character is >= '0' and <= '9');
    }

    public async Task<string> SendCodeAsync(string email, string? turnstileToken, string ip, CancellationToken cancellationToken)
    {
        if (!options.GachaWebExport.Enabled)
        {
            throw new WebExportException(503, ReturnCode.GachaLogServiceNotAllowed, "网页导出服务暂未开放。");
        }

        email = email.Trim();
        if (!new EmailAddressAttribute().IsValid(email) || email.Length > 254)
        {
            throw new WebExportException(400, ReturnCode.InvalidUserName, "请输入有效的邮箱地址。");
        }

        if (!await turnstile.VerifyAsync(turnstileToken, TurnstileService.GachaExportAction, cancellationToken).ConfigureAwait(false))
        {
            throw new WebExportException(400, ReturnCode.CaptchaVerifyFailed, "人机验证失败，请重新完成验证。");
        }

        string normalizedEmail = normalizer.NormalizeName(email)!;
        HutaoUser? user = await context.Users.AsNoTracking().SingleOrDefaultAsync(user => user.NormalizedUserName == normalizedEmail, cancellationToken).ConfigureAwait(false);
        ExportIdentity? identity = user is null ? null : new(user.Id, normalizedEmail);
        string requestId = ExportSecurity.CreateToken();
        string code = RandomNumberGenerator.GetInt32(1000000).ToString("D6", CultureInfo.InvariantCulture);
        int retryAfter = await store.ReserveSendAsync(normalizedEmail, ip, requestId, GetCodeHash(requestId, code), identity).ConfigureAwait(false);
        if (retryAfter > 0)
        {
            throw new WebExportException(429, ReturnCode.VerifyCodeTooFrequently, "发送请求过于频繁，请稍后重试。", retryAfter);
        }

        try
        {
            if (user is not null)
            {
                await mailer.SendGachaExportVerifyCodeAsync(user.UserName!, code).ConfigureAwait(false);
            }

            await store.ActivateCodeAsync(requestId).ConfigureAwait(false);
        }
        catch
        {
            await store.CancelCodeAsync(requestId).ConfigureAwait(false);
            throw new WebExportException(503, ReturnCode.InternalStateException, "邮件服务暂时不可用，请稍后重新发送。");
        }

        return requestId;
    }

    public async Task<string> VerifyCodeAsync(string requestId, string code, string ip, CancellationToken cancellationToken)
    {
        ExportIdentity? identity = await store.ConsumeCodeAsync(requestId, GetCodeHash(requestId, code), ip).ConfigureAwait(false);
        if (identity is null || !await UserExistsAsync(identity, cancellationToken).ConfigureAwait(false))
        {
            throw new WebExportException(400, ReturnCode.VerifyCodeNotAllowed, "验证码无效或已过期，请检查验证码或重新发送。");
        }

        string token = ExportSecurity.CreateToken();
        await store.SaveSessionAsync(ExportSecurity.Hash(token), identity).ConfigureAwait(false);
        return token;
    }

    public async Task<ExportIdentity> AuthorizeAsync(string? token, CancellationToken cancellationToken)
    {
        if (!ExportSecurity.IsToken(token))
        {
            throw Unauthorized();
        }

        string tokenHash = ExportSecurity.Hash(token!);
        ExportIdentity? identity = await store.GetSessionAsync(tokenHash).ConfigureAwait(false);
        if (identity is null)
        {
            throw Unauthorized();
        }

        if (!await UserExistsAsync(identity, cancellationToken).ConfigureAwait(false))
        {
            await store.DeleteSessionAsync(tokenHash).ConfigureAwait(false);
            throw Unauthorized();
        }

        return identity;
    }

    public Task<List<ExportEntrySummary>> GetEntriesAsync(ExportIdentity identity, CancellationToken cancellationToken)
    {
        return QueryItems(identity)
            .GroupBy(item => item.Uid)
            .Select(group => new ExportEntrySummary { Uid = group.Key, ItemCount = group.Count() })
            .OrderBy(entry => entry.Uid)
            .ToListAsync(cancellationToken);
    }

    public async Task<WebGachaRecordPage?> GetRecordsAsync(ExportIdentity identity, string uid, long? beforeId, CancellationToken cancellationToken, bool includeCapturingRadiance = false)
    {
        IQueryable<GachaBackupItem> archive = QueryItems(identity).Where(item => item.Uid == uid);
        IQueryable<GachaBackupItem> page = beforeId is long cursor ? archive.Where(item => item.Id < cursor) : archive;
        var items = await page
            .OrderByDescending(item => item.Id)
            .Select(item => new { item.Id, item.ItemId, item.GachaType, item.QueryType, item.Time })
            .Take(RecordsPageSize + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (items.Count == 0 && (beforeId is null || !await archive.AnyAsync(cancellationToken).ConfigureAwait(false)))
        {
            return null;
        }

        return new()
        {
            Items = items.Take(RecordsPageSize).Select(item => new WebGachaRecord
            {
                Id = item.Id.ToString(CultureInfo.InvariantCulture),
                ItemId = item.ItemId,
                GachaType = (int)item.GachaType,
                QueryType = (int)item.QueryType,
                Time = item.Time.ToUniversalTime(),
            }).ToList(),
            NextBeforeId = items.Count > RecordsPageSize ? items[RecordsPageSize - 1].Id.ToString(CultureInfo.InvariantCulture) : null,
            CapturingRadiance = includeCapturingRadiance && beforeId is null
                ? await GetCapturingRadianceAsync(archive, items[0].Id, cancellationToken).ConfigureAwait(false)
                : null,
        };
    }

    public async Task<UigfExport> ExportAsync(ExportIdentity identity, string[] uids, CancellationToken cancellationToken, int? recordLimit = null)
    {
        if (uids.Length is 0 or > 100 || uids.Any(uid => !IsValidUid(uid)))
        {
            throw new WebExportException(400, ReturnCode.InvalidRequestBody, "请选择有效的原神 UID。");
        }

        string[] selected = uids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        IQueryable<GachaBackupItem> archive = QueryItems(identity).Where(item => selected.Contains(item.Uid));
        IQueryable<GachaBackupItem> query = archive.OrderBy(item => item.Uid).ThenBy(item => item.Id);
        if (recordLimit is int limit)
        {
            query = query.Take(limit + 1);
        }

        List<GachaBackupItem> items = await query.ToListAsync(cancellationToken).ConfigureAwait(false);
        bool tooLarge = recordLimit.HasValue && items.Count > recordLimit.Value;
        HashSet<string> missing = new(selected, StringComparer.Ordinal);
        foreach (GachaBackupItem item in items)
        {
            missing.Remove(item.Uid);
            if (missing.Count == 0)
            {
                break;
            }
        }

        foreach (string uid in missing)
        {
            // A truncated page may omit a selected UID. Either backup source establishes ownership.
            if (!tooLarge || !await context.Users.AnyAsync(user => user.Id == identity.UserId && user.NormalizedUserName == identity.NormalizedUserName
                && (context.GachaItems.Any(row => row.UserId == user.Id && row.Uid == uid)
                    || context.DesktopGachaItems.Any(row => row.UserId == user.Id && row.Uid == uid)), cancellationToken).ConfigureAwait(false))
            {
                throw new WebExportException(403, ReturnCode.InvalidQueryString, "所选 UID 不属于此账号，或记录已不存在，请刷新列表后重试。");
            }
        }

        if (tooLarge)
        {
            throw new WebExportException(413, ReturnCode.InvalidRequestBody, "记录过多，请减少 UID 或分页读取。");
        }

        if (items.Any(item => !CanExportRecord(item.Id, item.ItemId, item.GachaType, item.QueryType)))
        {
            throw new WebExportException(422, ReturnCode.InvalidGachaLogItems, "所选记录包含无法转换为 UIGF 的数据，请联系管理员。");
        }

        return new()
        {
            Info = new()
            {
                ExportTimestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                ExportAppVersion = typeof(GachaWebExportService).Assembly.GetName().Version?.ToString() ?? "1.0.0",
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

    public async Task LogoutAsync(string? token)
    {
        if (ExportSecurity.IsToken(token))
        {
            await store.DeleteSessionAsync(ExportSecurity.Hash(token!)).ConfigureAwait(false);
        }
    }

    internal static bool CanExportRecord(long id, int itemId, GachaConfigType gachaType, GachaConfigType queryType)
    {
        return id > 0 && itemId > 0 && Enum.IsDefined(gachaType)
            && Enum.IsDefined(queryType) && queryType != GachaConfigType.SpeicalActivityAvatar;
    }

    private static WebExportException Unauthorized()
    {
        return new(401, ReturnCode.LoginFail, "导出验证已失效，请重新验证邮箱。");
    }

    private async Task<WebCapturingRadiance> GetCapturingRadianceAsync(IQueryable<GachaBackupItem> archive, long newestId, CancellationToken cancellationToken)
    {
        List<GachaBackupItem> characterWishes = await archive
            .Where(item => item.Id <= newestId && (item.GachaType == GachaConfigType.ActivityAvatar || item.GachaType == GachaConfigType.SpeicalActivityAvatar))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);
        if (characterWishes.Count == 0)
        {
            return new() { Availability = WebCapturingRadiance.NoCharacterHistory };
        }

        if (metadata is null)
        {
            return new() { Availability = WebCapturingRadiance.MetadataUnavailable };
        }

        try
        {
            uint[] ids = characterWishes.Select(item => (uint)item.ItemId).Distinct().ToArray();
            Dictionary<int, int> quality = await metadata.KnownItems.AsNoTracking()
                .Where(item => ids.Contains(item.Id))
                .ToDictionaryAsync(item => (int)item.Id, item => (int)item.Quality, cancellationToken)
                .ConfigureAwait(false);
            DateTime from = GachaRadianceCalculator.GetBannerTime(characterWishes.Min(item => item.Time));
            DateTime to = GachaRadianceCalculator.GetBannerTime(characterWishes.Max(item => item.Time));
            List<GachaEventInfo> banners = await metadata.GachaEvents.AsNoTracking()
                .Where(banner => (banner.Type == GachaConfigType.ActivityAvatar || banner.Type == GachaConfigType.SpeicalActivityAvatar)
                    && banner.From <= to && banner.To >= from)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);
            return GachaRadianceCalculator.Calculate(characterWishes, quality, banners);
        }
        catch (DbException)
        {
            // An unavailable metadata store should not prevent viewing or downloading the archive.
            return new() { Availability = WebCapturingRadiance.MetadataUnavailable };
        }
    }

    private string GetCodeHash(string requestId, string code)
    {
        // Keep existing email challenges verifiable when a maintainer changes the widget.
        string deploymentSecret = options.GetTurnstileOptions().SecretKey;
        if (string.IsNullOrWhiteSpace(deploymentSecret))
        {
            if (string.IsNullOrWhiteSpace(options.JwtRaw))
            {
                throw new WebExportException(503, ReturnCode.InternalStateException, "网页导出服务暂时不可用。");
            }

            deploymentSecret = ExportSecurity.HashCode(options.JwtRaw, "hutao-export", "email-code-v1");
        }

        return ExportSecurity.HashCode(deploymentSecret, requestId, code);
    }

    private Task<bool> UserExistsAsync(ExportIdentity identity, CancellationToken cancellationToken)
    {
        return context.Users.AsNoTracking().AnyAsync(user => user.Id == identity.UserId && user.NormalizedUserName == identity.NormalizedUserName, cancellationToken);
    }

    private IQueryable<GachaBackupItem> QueryItems(ExportIdentity identity)
    {
        return GachaLogService.QueryBackups(context, identity.UserId)
            .Where(_ => context.Users.Any(user => user.Id == identity.UserId && user.NormalizedUserName == identity.NormalizedUserName));
    }
}
