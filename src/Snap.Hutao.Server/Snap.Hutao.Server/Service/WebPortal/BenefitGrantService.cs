// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Entity.Redeem;
using Snap.Hutao.Server.Model.WebPortal;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class BenefitGrantService
{
    private static readonly long MaxExpiry = DateTimeOffset.MaxValue.ToUnixTimeSeconds();
    private readonly AppDbContext db;

    public BenefitGrantService(AppDbContext db)
    {
        this.db = db;
    }

    public async Task<object> GetRecentAsync(int actorId, int? userId, CancellationToken cancellationToken)
    {
        return await db.BenefitGrants.AsNoTracking()
            .Where(grant => grant.ActorId == actorId && grant.UserId == userId)
            .OrderByDescending(grant => grant.CreatedAt)
            .ThenByDescending(grant => grant.Id)
            .Take(10)
            .Select(grant => new
            {
                operationId = grant.Id,
                service = grant.Service == RedeemCodeTargetServiceType.GachaLog ? "gachaLog" : "cdn",
                days = grant.Days,
                affectedUsers = grant.AffectedUsers,
                createdAt = grant.CreatedAt,
                expiresAt = grant.ExpiresAt,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<(AccountManagementResult Result, BenefitGrant? Grant)> GrantAsync(
        int actorId, int? userId, BenefitGrantRequest request, CancellationToken cancellationToken)
    {
        RedeemCodeTargetServiceType service = request.Service switch
        {
            "gachaLog" => RedeemCodeTargetServiceType.GachaLog,
            "cdn" => RedeemCodeTargetServiceType.Cdn,
            _ => RedeemCodeTargetServiceType.None,
        };

        if (service is RedeemCodeTargetServiceType.None || request.OperationId == Guid.Empty || request.Days <= 0)
        {
            return (AccountManagementResult.Invalid, null);
        }

        BenefitGrant grant = new()
        {
            Id = request.OperationId,
            ActorId = actorId,
            UserId = userId,
            Service = service,
            Days = request.Days,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        };
        if (await FindAsync(grant.Id, cancellationToken).ConfigureAwait(false) is { } existing)
        {
            return Replay(existing, grant);
        }

        try
        {
            return await ApplyAsync(grant, cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Another request may have inserted the same operation while this request was waiting.
            if (await FindAsync(grant.Id, cancellationToken).ConfigureAwait(false) is { } committed)
            {
                return Replay(committed, grant);
            }

            throw;
        }
        finally
        {
            db.Entry(grant).State = EntityState.Detached;
        }
    }

    private static (AccountManagementResult, BenefitGrant?) Replay(BenefitGrant existing, BenefitGrant requested)
    {
        return existing.ActorId == requested.ActorId && existing.UserId == requested.UserId
            && existing.Service == requested.Service && existing.Days == requested.Days
            ? (AccountManagementResult.Success, existing)
            : (AccountManagementResult.Conflict, null);
    }

    private Task<BenefitGrant?> FindAsync(Guid operationId, CancellationToken cancellationToken)
    {
        return db.BenefitGrants.AsNoTracking().SingleOrDefaultAsync(grant => grant.Id == operationId, cancellationToken);
    }

    private async Task<(AccountManagementResult, BenefitGrant?)> ApplyAsync(BenefitGrant grant, CancellationToken cancellationToken)
    {
        long seconds = grant.Days * 86_400L;
        long latestStart = MaxExpiry - seconds;
        long now = grant.CreatedAt;
        if (now > latestStart)
        {
            return (AccountManagementResult.Invalid, null);
        }

        using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        db.BenefitGrants.Add(grant);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        IQueryable<HutaoUser> targets = db.Users;
        if (grant.UserId is { } userId)
        {
            targets = targets.Where(user => user.Id == userId);
        }

        // Mark overflow in the transaction so a single out-of-range account can reject the entire grant.
        long overflow = MaxExpiry + 1;
        string revision = Guid.NewGuid().ToString();
        bool gacha = grant.Service is RedeemCodeTargetServiceType.GachaLog;
        grant.AffectedUsers = gacha
            ? await targets.ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.GachaLogExpireAt, user => user.GachaLogExpireAt > latestStart ? overflow
                    : (user.GachaLogExpireAt < now ? now : user.GachaLogExpireAt) + seconds)
                .SetProperty(user => user.ConcurrencyStamp, revision), cancellationToken).ConfigureAwait(false)
            : await targets.ExecuteUpdateAsync(setters => setters
                .SetProperty(user => user.CdnExpireAt, user => user.CdnExpireAt > latestStart ? overflow
                    : (user.CdnExpireAt < now ? now : user.CdnExpireAt) + seconds)
                .SetProperty(user => user.ConcurrencyStamp, revision), cancellationToken).ConfigureAwait(false);

        IQueryable<long> expiries = gacha ? targets.Select(user => user.GachaLogExpireAt) : targets.Select(user => user.CdnExpireAt);
        if (grant.UserId.HasValue)
        {
            if (grant.AffectedUsers == 0)
            {
                return (AccountManagementResult.NotFound, null);
            }

            grant.ExpiresAt = await expiries.SingleAsync(cancellationToken).ConfigureAwait(false);
            if (grant.ExpiresAt > MaxExpiry)
            {
                return (AccountManagementResult.Invalid, null);
            }
        }
        else if (await expiries.AnyAsync(expiry => expiry > MaxExpiry, cancellationToken).ConfigureAwait(false))
        {
            return (AccountManagementResult.Invalid, null);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (AccountManagementResult.Success, grant);
    }
}
