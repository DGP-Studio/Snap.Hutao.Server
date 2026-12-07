// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.OAuth;
using System.Globalization;

namespace Snap.Hutao.Server.Service.Licensing;

public sealed class AccessionService
{
    private const int PageSize = 25;
    private readonly AppDbContext database;
    private readonly PassportService passports;
    private readonly MailService mail;
    private readonly ILogger<AccessionService> logger;

    public AccessionService(AppDbContext database, PassportService passports, MailService mail, ILogger<AccessionService> logger)
    {
        this.database = database;
        this.passports = passports;
        this.mail = mail;
        this.logger = logger;
    }

    internal async Task<object> ReadAsync(HutaoUser user, CancellationToken cancellationToken)
    {
        var application = await database.Licenses.AsNoTracking()
            .Where(item => item.UserId == user.Id)
            .OrderByDescending(item => item.Status == ReviewStatus.Pending).ThenByDescending(item => item.PrimaryId)
            .Select(item => new { item.Status, item.SubmittedAt, item.ReviewedAt, item.RejectionReason })
            .FirstOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        string? githubUsername = await database.OAuthBindIdentities.AsNoTracking()
            .Where(binding => binding.UserId == user.Id && binding.ProviderKind == OAuthProviderKind.Github)
            .Select(binding => binding.DisplayName)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        return new
        {
            isLicensedDeveloper = user.IsLicensedDeveloper,
            githubUsername,
            application = application is null ? null : new
            {
                status = application.Status.ToString().ToLowerInvariant(),
                submittedAt = application.SubmittedAt,
                reviewedAt = application.ReviewedAt,
                rejectionReason = application.RejectionReason,
            },
        };
    }

    internal async Task<ApplicationProcessResult> SubmitAsync(int userId, WebLicenseRequest request, string projectUrl, CancellationToken cancellationToken)
    {
        string address;
        using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            HutaoUser? user = await passports.LoadAccountForUpdateAsync(userId).ConfigureAwait(false);
            if (user?.UserName is null)
            {
                return ApplicationProcessResult.AccountMissing;
            }

            if (user.IsLicensedDeveloper)
            {
                return ApplicationProcessResult.AlreadyLicensed;
            }

            if (await database.Licenses.AnyAsync(item => item.UserId == userId && item.Status == ReviewStatus.Pending, cancellationToken).ConfigureAwait(false))
            {
                return ApplicationProcessResult.Pending;
            }

            address = user.UserName;
            database.Licenses.Add(new()
            {
                UserId = userId,
                ProjectUrl = projectUrl,
                ApplicantName = request.ApplicantName.Trim(),
                GithubUsername = request.GithubUsername,
                ProjectRole = request.ProjectRole,
                OpenSourceLicense = request.OpenSourceLicense,
                NoGameCheating = request.NoGameCheating,
                ResourceCopyright = request.ResourceCopyright,
                SubmittedAt = DateTime.UtcNow,
            });
            await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await mail.SendOpenSourceLicenseApplicationNotificationAsync(address, projectUrl).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            logger.LogWarning("Developer license application mail failed ({ExceptionType})", exception.GetType().Name);
        }

        return ApplicationProcessResult.Success;
    }

    internal async Task<object> ListAsync(bool processed, long? beforeId, CancellationToken cancellationToken)
    {
        var records = await database.Licenses.AsNoTracking()
            .Where(item => (item.Status != ReviewStatus.Pending) == processed && (beforeId == null || item.PrimaryId < beforeId))
            .OrderByDescending(item => item.PrimaryId).Take(PageSize + 1)
            .Select(item => new
            {
                item.PrimaryId, item.UserId, Account = item.User.UserName, item.ProjectUrl, item.ApplicantName, item.GithubUsername,
                item.ProjectRole, item.OpenSourceLicense, item.NoGameCheating, item.ResourceCopyright, item.Status,
                item.SubmittedAt, item.ReviewedAt, item.ReviewerId, item.RejectionReason,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);
        return new
        {
            items = records.Take(PageSize).Select(item => new
            {
                id = item.PrimaryId.ToString(CultureInfo.InvariantCulture),
                userId = item.UserId,
                account = item.Account,
                projectUrl = item.ProjectUrl,
                applicantName = item.ApplicantName,
                githubUsername = item.GithubUsername,
                projectRole = item.ProjectRole,
                openSourceLicense = item.OpenSourceLicense,
                noGameCheating = item.NoGameCheating,
                resourceCopyright = item.ResourceCopyright,
                legacy = item.ApplicantName is null,
                status = item.Status.ToString().ToLowerInvariant(),
                submittedAt = item.SubmittedAt,
                reviewedAt = item.ReviewedAt,
                reviewerId = item.ReviewerId,
                rejectionReason = item.RejectionReason,
            }),
            nextBeforeId = records.Count > PageSize ? records[PageSize - 1].PrimaryId.ToString(CultureInfo.InvariantCulture) : null,
        };
    }

    internal async Task<int> ReviewAsync(long id, int actorId, ReviewDecision decision, CancellationToken cancellationToken)
    {
        int? userId = await database.Licenses.AsNoTracking().Where(item => item.PrimaryId == id)
            .Select(item => (int?)item.UserId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (userId is null)
        {
            return StatusCodes.Status404NotFound;
        }

        string? address = null;
        using (var transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            HutaoUser? user = await passports.LoadAccountForUpdateAsync(userId.Value).ConfigureAwait(false);
            LicenseApplicationRecord? application = await database.Licenses.SingleOrDefaultAsync(item => item.PrimaryId == id, cancellationToken).ConfigureAwait(false);
            if (user is null || application is null)
            {
                return StatusCodes.Status404NotFound;
            }

            if (application.Status != ReviewStatus.Pending)
            {
                return StatusCodes.Status409Conflict;
            }

            application.ReviewedAt = DateTime.UtcNow;
            application.ReviewerId = actorId;
            if (decision.Approve is true)
            {
                application.Status = ReviewStatus.Approved;
                user.IsLicensedDeveloper = true;
                user.ConcurrencyStamp = Guid.NewGuid().ToString();
                address = user.UserName;
            }
            else
            {
                application.Status = ReviewStatus.Rejected;
                application.RejectionReason = decision.Reason!.Trim();
            }

            await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        if (address is not null)
        {
            try
            {
                await mail.SendOpenSourceLicenseNotificationApprovalAsync(address).ConfigureAwait(false);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                logger.LogWarning("Developer license approval mail failed ({ExceptionType})", exception.GetType().Name);
            }
        }

        return StatusCodes.Status204NoContent;
    }
}
