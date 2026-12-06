// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Storage;
using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Entity.Redeem;
using Snap.Hutao.Server.Model.Redeem;
using Snap.Hutao.Server.Service.Expire;

namespace Snap.Hutao.Server.Service.Redeem;

// Scoped
public sealed class RedeemService
{
    private static readonly AsyncLock RedeemLock = new();
    private readonly GachaLogExpireService gachaLogExpireService;
    private readonly CdnExpireService cdnExpireService;
    private readonly AppDbContext appDbContext;

    public RedeemService(IServiceProvider serviceProvider)
    {
        gachaLogExpireService = serviceProvider.GetRequiredService<GachaLogExpireService>();
        cdnExpireService = serviceProvider.GetRequiredService<CdnExpireService>();
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
    }

    public Task<RedeemUseResponse> UseRedeemCodeAsync(RedeemUseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request.Username);
        string normalizedUsername = request.Username.ToUpperInvariant();
        return UseRedeemCodeAsync(request.Code, appDbContext.Users.Where(user => user.UserName == normalizedUsername));
    }

    public Task<RedeemUseResponse> UseRedeemCodeAsync(int userId, string code)
    {
        return UseRedeemCodeAsync(code, appDbContext.Users.Where(user => user.Id == userId));
    }

    public async Task<RedeemGenerateResponse> GenerateRedeemCodesAsync(RedeemGenerateRequest req)
    {
        List<string> codes = [];
        for (uint i = 0; i < req.Count; i++)
        {
            RedeemCode code = new()
            {
                Code = Guid.NewGuid().ToString().ToUpperInvariant()[..18],
                Type = req.Type,
                ServiceType = req.ServiceType,
                Value = req.Value,
                Description = req.Description,
                Creator = req.Creator,
                CreateTime = DateTimeOffset.UtcNow,
            };

            if (code.Type.HasFlag(RedeemCodeType.TimeLimited))
            {
                code.ExpireTime = req.ExpireTime;
            }

            if (code.Type.HasFlag(RedeemCodeType.TimesLimited))
            {
                code.TimesAllowed = req.Times;
            }

            // Avoid generating duplicate code
            if (!await appDbContext.RedeemCodes.AnyAsync(c => c.Code == code.Code).ConfigureAwait(false))
            {
                codes.Add(code.Code);
                await appDbContext.RedeemCodes.AddAndSaveAsync(code).ConfigureAwait(false);
            }
        }

        return new(codes);
    }

    private async Task<RedeemUseResponse> UseRedeemCodeAsync(string value, IQueryable<HutaoUser> users)
    {
        using (await RedeemLock.LockAsync().ConfigureAwait(false))
        {
            if (value.Length is not 18)
            {
                return new(RedeemStatus.Invalid);
            }

            if (await appDbContext.RedeemCodes.Where(c => c.Code == value).SingleOrDefaultAsync().ConfigureAwait(false) is not { } code)
            {
                return new(RedeemStatus.NotExists);
            }

            if (await users.SingleOrDefaultAsync().ConfigureAwait(false) is not { } user)
            {
                return new(RedeemStatus.NoSuchUser);
            }

            int userId = user.Id;
            if (await appDbContext.RedeemCodeUseItems.AnyAsync(i => i.RedeemCodeId == code.Id && i.UsedBy == userId).ConfigureAwait(false))
            {
                return new(RedeemStatus.AlreadyUsed);
            }

            if (code.Type.HasFlag(RedeemCodeType.TimeLimited))
            {
                if (code.ExpireTime <= DateTimeOffset.UtcNow)
                {
                    return new(RedeemStatus.Expired);
                }
            }

            if (code.Type.HasFlag(RedeemCodeType.TimesLimited))
            {
                if (code.TimesAllowed <= await appDbContext.RedeemCodeUseItems.Where(i => i.RedeemCodeId == code.Id).CountAsync().ConfigureAwait(false))
                {
                    return new(RedeemStatus.NotEnough);
                }
            }

            return await ExtendTermForUserByCodeAsync(user, code).ConfigureAwait(false);
        }
    }

    private async ValueTask<RedeemUseResponse> ExtendTermForUserByCodeAsync(HutaoUser user, RedeemCode code)
    {
        using (IDbContextTransaction transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false))
        {
            await appDbContext.LockAccountAsync(user.Id).ConfigureAwait(false);
            var entry = appDbContext.Entry(user);
            await entry.ReloadAsync().ConfigureAwait(false);
            if (entry.State is EntityState.Detached)
            {
                return new(RedeemStatus.NoSuchUser);
            }

            IExpireService expireService = code.ServiceType switch
            {
                RedeemCodeTargetServiceType.GachaLog => gachaLogExpireService,
                RedeemCodeTargetServiceType.Cdn => cdnExpireService,
                _ => throw new NotSupportedException(),
            };

            TermExtendResult result = await expireService.ExtendTermForUserAsync(appDbContext.Users, user, code.Value).ConfigureAwait(false);
            if (result.Kind is TermExtendResultKind.NoSuchUser)
            {
                return new(RedeemStatus.NoSuchUser);
            }

            if (result.Kind is TermExtendResultKind.DbError)
            {
                return new(RedeemStatus.DbError);
            }

            RedeemCodeUseItem useItem = new()
            {
                RedeemCodeId = code.Id,
                UsedBy = user.Id,
                UseTime = DateTimeOffset.UtcNow,
            };

            await appDbContext.RedeemCodeUseItems.AddAndSaveAsync(useItem);
            await transaction.CommitAsync().ConfigureAwait(false);

            return new(RedeemStatus.Ok, code.ServiceType, code.Value, result.ExpiredAt);
        }
    }
}
