// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.OpenSource;
using Snap.Hutao.Server.Service.Turnstile;

namespace Snap.Hutao.Server.Service.Licensing;

// Scoped
public sealed class AccessionService
{
    private readonly TurnstileService turnstile;
    private readonly UserManager<HutaoUser> userManager;
    private readonly AppDbContext appDbContext;
    private readonly MailService mailService;

    public AccessionService(IServiceProvider serviceProvider)
    {
        turnstile = serviceProvider.GetRequiredService<TurnstileService>();
        userManager = serviceProvider.GetRequiredService<UserManager<HutaoUser>>();
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        mailService = serviceProvider.GetRequiredService<MailService>();
    }

    public async ValueTask<ApplicationProcessResult> ProcessApplicationAsync(LicenseApplication info, CancellationToken cancellationToken = default, int? accountId = null)
    {
        if (!accountId.HasValue && !await turnstile.VerifyAsync(info.Token, TurnstileService.LicenseApplicationAction, cancellationToken).ConfigureAwait(false))
        {
            return ApplicationProcessResult.TurnstileVerificationFailed;
        }

        string? normalizedName = accountId.HasValue ? null : userManager.NormalizeName(info.UserName);
        int? userId = accountId ?? await appDbContext.Users.Where(candidate => candidate.NormalizedUserName == normalizedName)
            .Select(candidate => (int?)candidate.Id).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (userId is null)
        {
            return ApplicationProcessResult.UsetNotExists;
        }

        string code = RandomHelper.GetUpperAndNumberString(32);
        string address;
        using (var transaction = await appDbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            await appDbContext.LockAccountAsync(userId.Value).ConfigureAwait(false);
            HutaoUser? user = await appDbContext.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId.Value, cancellationToken).ConfigureAwait(false);
            if (user?.UserName is null || (!accountId.HasValue && !string.Equals(user.NormalizedUserName, normalizedName, StringComparison.Ordinal)))
            {
                return ApplicationProcessResult.UsetNotExists;
            }

            if (await appDbContext.Licenses.AnyAsync(item => item.UserId == user.Id, cancellationToken).ConfigureAwait(false))
            {
                return ApplicationProcessResult.AlreadyApplied;
            }

            address = user.UserName;
            appDbContext.Licenses.Add(new()
            {
                UserId = user.Id,
                ProjectUrl = info.ProjectUrl,
                ApprovalCode = code,
            });
            await appDbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        await mailService.SendApproveOpenSourceLicenseNotificationAsync(address, info.ProjectUrl, code).ConfigureAwait(false);
        return ApplicationProcessResult.Ok;
    }

    public async ValueTask<ApplicationApproveResult> ApproveApplicationAsync(string userName, string code)
    {
        string normalizedName = userManager.NormalizeName(userName);
        int? userId = await appDbContext.Users.Where(candidate => candidate.NormalizedUserName == normalizedName)
            .Select(candidate => (int?)candidate.Id).SingleOrDefaultAsync().ConfigureAwait(false);
        if (userId is null)
        {
            return ApplicationApproveResult.UsetNotExists;
        }

        if (string.IsNullOrEmpty(code))
        {
            return ApplicationApproveResult.NoSuchApplication;
        }

        using (var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false))
        {
            await appDbContext.LockAccountAsync(userId.Value).ConfigureAwait(false);
            HutaoUser? user = await appDbContext.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId.Value).ConfigureAwait(false);
            if (user is null || !string.Equals(user.NormalizedUserName, normalizedName, StringComparison.Ordinal))
            {
                return ApplicationApproveResult.UsetNotExists;
            }

            LicenseApplicationRecord? record = await appDbContext.Licenses
                .SingleOrDefaultAsync(item => item.UserId == user.Id && !item.IsRevoked && item.ApprovalCode == code)
                .ConfigureAwait(false);
            if (record is null || (record.IsApproved && !user.IsLicensedDeveloper))
            {
                return ApplicationApproveResult.NoSuchApplication;
            }

            if (record.IsApproved)
            {
                return ApplicationApproveResult.Ok;
            }

            record.IsApproved = true;
            user.IsLicensedDeveloper = true;
            user.ConcurrencyStamp = Guid.NewGuid().ToString();
            await appDbContext.SaveChangesAsync().ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);
        }

        await mailService.SendOpenSourceLicenseNotificationApprovalAsync(userName).ConfigureAwait(false);
        return ApplicationApproveResult.Ok;
    }
}
