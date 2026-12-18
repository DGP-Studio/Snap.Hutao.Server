// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.OAuth;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class AccountManagementService
{
    private const int PageSize = 25;
    private readonly AppDbContext db;
    private readonly UserManager<HutaoUser> users;
    private readonly PassportService passports;

    public AccountManagementService(AppDbContext db, UserManager<HutaoUser> users, PassportService passports)
    {
        this.db = db;
        this.users = users;
        this.passports = passports;
    }

    public async Task<object> SearchAsync(UserSearch search, CancellationToken cancellationToken)
    {
        IQueryable<HutaoUser> query = db.Users.AsNoTracking();
        if (search.UserId is { } id)
        {
            query = query.Where(user => user.Id == id);
        }

        if (search.Email?.Trim() is { Length: > 0 } email)
        {
            string normalized = users.NormalizeName(email);
            query = query.Where(user => user.NormalizedUserName != null && user.NormalizedUserName.Contains(normalized));
        }

        if (search.Maintainer is { } maintainer)
        {
            query = query.Where(user => user.IsMaintainer == maintainer);
        }

        if (search.Developer is { } developer)
        {
            query = query.Where(user => user.IsLicensedDeveloper == developer);
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (search.GachaActive is { } gacha)
        {
            query = query.Where(user => (user.IsLicensedDeveloper || user.GachaLogExpireAt > now) == gacha);
        }

        if (search.CdnActive is { } cdn)
        {
            query = query.Where(user => (user.IsLicensedDeveloper || user.CdnExpireAt > now) == cdn);
        }

        int total = await query.CountAsync(cancellationToken).ConfigureAwait(false);
        var items = await query.OrderBy(user => user.Id).Skip((search.Page - 1) * PageSize).Take(PageSize)
            .Select(user => new
            {
                id = user.Id,
                userName = user.UserName,
                isMaintainer = user.IsMaintainer,
                isLicensedDeveloper = user.IsLicensedDeveloper,
                gachaLogExpireAt = user.GachaLogExpireAt,
                cdnExpireAt = user.CdnExpireAt,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new { items, total, page = search.Page, pageSize = PageSize };
    }

    public async Task<object?> GetAsync(int userId, CancellationToken cancellationToken)
    {
        var account = await db.Users.AsNoTracking().Where(user => user.Id == userId)
            .Select(user => new
            {
                id = user.Id,
                userName = user.UserName,
                isMaintainer = user.IsMaintainer,
                isLicensedDeveloper = user.IsLicensedDeveloper,
                gachaLogExpireAt = user.GachaLogExpireAt,
                cdnExpireAt = user.CdnExpireAt,
                revision = user.ConcurrencyStamp,
                discordLinked = db.OAuthBindIdentities.Any(binding => binding.UserId == user.Id && binding.ProviderKind == OAuthProviderKind.Discord),
                githubLinked = db.OAuthBindIdentities.Any(binding => binding.UserId == user.Id && binding.ProviderKind == OAuthProviderKind.Github),
            })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return null;
        }

        var recovery = await db.AccountEmailRecoveries.AsNoTracking().Where(item => item.UserId == userId)
            .Select(item => new { item.Revision, item.Status, item.ExpiresAt })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var history = await db.AccountManagementAudits.AsNoTracking().Where(item => item.UserId == userId)
            .OrderByDescending(item => item.Id).Take(30)
            .Select(item => new { id = item.Id, actorId = item.ActorId, action = item.Action, reason = item.Reason, createdAt = item.CreatedAt })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            account,
            recovery = recovery is null ? null : new
            {
                revision = recovery.Revision,
                status = recovery.Status == AccountEmailRecoveryService.Pending && recovery.ExpiresAt <= now ? "expired" : recovery.Status,
                expiresAt = recovery.ExpiresAt,
            },
            history,
        };
    }

    public async Task<AccountManagementResult> SetDeveloperAsync(int actorId, int userId, DeveloperIdentityUpdate update, CancellationToken cancellationToken)
    {
        using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        HutaoUser? user = await passports.LoadAccountForUpdateAsync(userId).ConfigureAwait(false);
        if (user is null)
        {
            return AccountManagementResult.NotFound;
        }

        bool enabled = update.Enabled!.Value;
        DateTime now = DateTime.UtcNow;
        IQueryable<LicenseApplicationRecord> licenseRequests = db.Licenses.Where(application => application.UserId == userId
            && (application.Status == ReviewStatus.Pending || (!enabled && application.Status == ReviewStatus.Approved)));
        IQueryable<DesktopApplicationRequest> pendingApps = db.DesktopApplicationRequests
            .Where(application => application.UserId == userId
                && (application.Status == ReviewStatus.Pending || application.Status == ReviewStatus.PendingProfileRegistration));

        if (!string.Equals(user.ConcurrencyStamp, update.Revision, StringComparison.Ordinal))
        {
            bool alreadyApplied = user.IsLicensedDeveloper == enabled
                && !await licenseRequests.AnyAsync(cancellationToken).ConfigureAwait(false)
                && (enabled || !await pendingApps.AnyAsync(cancellationToken).ConfigureAwait(false));
            return alreadyApplied ? AccountManagementResult.Success : AccountManagementResult.Conflict;
        }

        int resolvedLicenses = await licenseRequests.ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Status, enabled ? ReviewStatus.Approved : ReviewStatus.Revoked)
            .SetProperty(item => item.ReviewedAt, item => item.ReviewedAt ?? now)
            .SetProperty(item => item.ReviewerId, item => item.ReviewerId ?? actorId), cancellationToken).ConfigureAwait(false);

        int closedApps = enabled ? 0 : await pendingApps.ExecuteUpdateAsync(setters => setters
            .SetProperty(item => item.Status, ReviewStatus.Revoked)
            .SetProperty(item => item.ReviewedAt, now)
            .SetProperty(item => item.ReviewerId, actorId), cancellationToken).ConfigureAwait(false);

        if (user.IsLicensedDeveloper == enabled && resolvedLicenses == 0 && closedApps == 0)
        {
            return AccountManagementResult.Success;
        }

        user.IsLicensedDeveloper = enabled;
        user.ConcurrencyStamp = Guid.NewGuid().ToString();

        db.AccountManagementAudits.Add(new()
        {
            UserId = userId,
            ActorId = actorId,
            Action = enabled ? "developerGranted" : "developerRevoked",
            Reason = update.Reason.Trim(),
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return AccountManagementResult.Conflict;
        }

        return AccountManagementResult.Success;
    }
}
