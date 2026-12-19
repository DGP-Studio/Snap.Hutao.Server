// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.Authorization;

namespace Snap.Hutao.Server.Service.DesktopAuth;

public sealed class DesktopApplicationService
{
    internal const int ReviewPageSize = 25;

    private const int MaxPendingRequests = 5;
    private readonly AppDbContext database;
    private readonly PassportService passports;

    public DesktopApplicationService(AppDbContext database, PassportService passports)
    {
        this.database = database;
        this.passports = passports;
    }

    internal Task<object> ListRequestsAsync(int userId, CancellationToken cancellationToken)
    {
        var query = database.DesktopApplicationRequests.AsNoTracking().Where(item => item.UserId == userId);
        return ReadRequestsAsync(query, includeAccount: false, page: null, cancellationToken);
    }

    internal Task<object> ListReviewRequestsAsync(bool processed, int page, CancellationToken cancellationToken)
    {
        var query = database.DesktopApplicationRequests.AsNoTracking()
            .Where(item => (item.Status != ReviewStatus.Pending && item.Status != ReviewStatus.PendingProfileRegistration) == processed);
        return ReadRequestsAsync(query, includeAccount: true, page, cancellationToken);
    }

    internal async Task<(Guid? ClientId, string? Error)> RegisterAsync(RegisterDesktopApplication request, CancellationToken cancellationToken)
    {
        var (details, error) = Normalize(request);
        if (details is null)
        {
            return (null, error);
        }

        DesktopApplication application = CreateApplication(details);
        database.DesktopApplications.Add(application);
        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (application.Id, null);
    }

    internal async Task<int> AssignOwnerAsync(Guid clientId, int actorId, AssignDesktopApplicationOwner request, CancellationToken cancellationToken)
    {
        using var transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        // Take both locks before the first snapshot read. Two maintainers may select different accounts.
        await database.LockAccountAsync(request.UserId, cancellationToken).ConfigureAwait(false);
        await LockApplicationAsync(clientId, cancellationToken).ConfigureAwait(false);
        DesktopApplication? app = await database.DesktopApplications
            .SingleOrDefaultAsync(item => item.Id == clientId, cancellationToken).ConfigureAwait(false);
        if (app is null)
        {
            return StatusCodes.Status404NotFound;
        }

        string? account = await database.Users.Where(user => user.Id == request.UserId && user.IsLicensedDeveloper)
            .Select(user => user.UserName).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (app.DisabledAt.HasValue || account is null || !string.Equals(account, request.UserName, StringComparison.Ordinal))
        {
            return StatusCodes.Status409Conflict;
        }

        if (await GetOwnerIdAsync(clientId, cancellationToken).ConfigureAwait(false) is int ownerId)
        {
            return ownerId == request.UserId ? StatusCodes.Status204NoContent : StatusCodes.Status409Conflict;
        }

        // Deleting a Passport cascades to its ownership row. The application retains the new revision.
        if (app.OwnerRevision != request.OwnerRevision)
        {
            return StatusCodes.Status409Conflict;
        }

        app.OwnerRevision = Guid.NewGuid();
        DateTimeOffset now = DateTimeOffset.UtcNow;
        database.DesktopApplicationRequests.Add(new()
        {
            Id = Guid.NewGuid(),
            SubmissionId = Guid.NewGuid(),
            UserId = request.UserId,
            ApplicationId = app.Id,
            Name = app.Name,
            Publisher = app.Publisher,
            ProjectUrl = app.ProjectUrl,
            RedirectUri = app.RedirectUri,
            Scopes = app.Scopes,
            Status = ReviewStatus.Approved,
            CreatedAt = now.UtcDateTime,
            ReviewedAt = now.UtcDateTime,
            ReviewerId = actorId,
        });
        database.AccountManagementAudits.Add(new()
        {
            UserId = request.UserId,
            ActorId = actorId,
            Action = "desktopOwnerAssigned",
            Reason = $"Client ID: {clientId}",
            CreatedAt = now.ToUnixTimeSeconds(),
        });
        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return StatusCodes.Status204NoContent;
    }

    internal async Task<(int Status, Guid? Id, string? Error)> SubmitAsync(int userId, SubmitDesktopApplication request, CancellationToken cancellationToken)
    {
        if (request.SubmissionId == Guid.Empty)
        {
            return (StatusCodes.Status400BadRequest, null, "invalidRequest");
        }

        var (details, error) = Normalize(request.Application);
        if (details is null)
        {
            return (StatusCodes.Status400BadRequest, null, error);
        }

        return await SaveRequestAsync(userId, request.SubmissionId, details, null, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<(int Status, Guid? Id, string? Error)> SubmitScopeChangeAsync(int userId, Guid clientId, SubmitDesktopScopeChange request, CancellationToken cancellationToken)
    {
        if (request.SubmissionId == Guid.Empty || !DesktopProtocol.TryParseScope(request.Scope, out DesktopScope scopes))
        {
            return (StatusCodes.Status400BadRequest, null, "invalidRequest");
        }

        return await SaveRequestAsync(userId, request.SubmissionId, new() { Scopes = scopes }, clientId, cancellationToken).ConfigureAwait(false);
    }

    internal async Task<int> ReviewAsync(Guid id, int actorId, ReviewDecision decision, CancellationToken cancellationToken)
    {
        int? userId = await database.DesktopApplicationRequests.AsNoTracking().Where(item => item.Id == id)
            .Select(item => (int?)item.UserId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (userId is null)
        {
            return StatusCodes.Status404NotFound;
        }

        using var transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        HutaoUser? owner = await passports.LoadAccountForUpdateAsync(userId.Value).ConfigureAwait(false);
        DesktopApplicationRequest? request = await database.DesktopApplicationRequests.SingleOrDefaultAsync(item => item.Id == id, cancellationToken).ConfigureAwait(false);
        if (owner is null || request is null)
        {
            return StatusCodes.Status404NotFound;
        }

        if (!owner.IsLicensedDeveloper || request.Status is not (ReviewStatus.Pending or ReviewStatus.PendingProfileRegistration))
        {
            return StatusCodes.Status409Conflict;
        }

        request.ReviewedAt = DateTime.UtcNow;
        request.ReviewerId = actorId;
        if (decision.Approve is true)
        {
            // Older consoles echoed ReviewedScope even for permissions they did not render.
            bool profile = request.Scopes.HasFlag(DesktopScope.Profile);
            string? displayed = decision.DisplayedScope ?? (profile ? null : decision.ReviewedScope);
            if ((profile || request.TargetClientId.HasValue || request.Scopes.HasFlag(DesktopScope.GachaDelete) || displayed is not null)
                && (!DesktopProtocol.TryParseScope(displayed, out DesktopScope reviewed) || reviewed != request.Scopes))
            {
                return StatusCodes.Status409Conflict;
            }

            if (request.TargetClientId is Guid target)
            {
                int updated = await database.DesktopApplications
                    .Where(app => app.Id == target && app.DisabledAt == null
                        && database.DesktopApplicationRequests.Any(original => original.UserId == userId && original.ApplicationId == app.Id))
                    .ExecuteUpdateAsync(setters => setters.SetProperty(app => app.Scopes, app => app.Scopes | request.Scopes), cancellationToken).ConfigureAwait(false);
                if (updated != 1)
                {
                    return StatusCodes.Status409Conflict;
                }
            }
            else
            {
                DesktopApplication application = CreateApplication(request);
                database.DesktopApplications.Add(application);
                request.Application = application;
            }

            request.Status = ReviewStatus.Approved;
        }
        else
        {
            request.Status = ReviewStatus.Rejected;
            request.RejectionReason = decision.Reason!.Trim();
        }

        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return StatusCodes.Status204NoContent;
    }

    internal async Task<int> DisableOwnedAsync(int userId, Guid clientId, CancellationToken cancellationToken)
    {
        using var transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await passports.LoadAccountForUpdateAsync(userId).ConfigureAwait(false) is not { IsLicensedDeveloper: true })
        {
            return StatusCodes.Status403Forbidden;
        }

        bool ownsApplication = await database.DesktopApplicationRequests
            .AnyAsync(item => item.UserId == userId && item.ApplicationId == clientId, cancellationToken).ConfigureAwait(false);
        if (!ownsApplication)
        {
            return StatusCodes.Status404NotFound;
        }

        await DisableAndCloseRequestsAsync(clientId, userId, cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return StatusCodes.Status204NoContent;
    }

    internal async Task DisableAsync(Guid clientId, int actorId, CancellationToken cancellationToken)
    {
        int? ownerId = await GetOwnerIdAsync(clientId, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            using var transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            if (ownerId.HasValue)
            {
                await database.LockAccountAsync(ownerId.Value, cancellationToken).ConfigureAwait(false);
            }

            await LockApplicationAsync(clientId, cancellationToken).ConfigureAwait(false);
            int? currentOwner = await GetOwnerIdAsync(clientId, cancellationToken).ConfigureAwait(false);
            if (currentOwner != ownerId)
            {
                // Assignment won the race. Restart in account-before-application lock order.
                ownerId = currentOwner;
                continue;
            }

            await DisableAndCloseRequestsAsync(clientId, actorId, cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return;
        }
    }

    private static async Task<object> ReadRequestsAsync(IQueryable<DesktopApplicationRequest> query, bool includeAccount, int? page, CancellationToken cancellationToken)
    {
        var ordered = query.OrderByDescending(item => item.CreatedAt).ThenBy(item => item.Id);
        var requests = await (page is int number ? ordered.Skip((number - 1) * ReviewPageSize).Take(ReviewPageSize + 1) : ordered)
            .Select(item => new
            {
                item.Id, item.UserId, Account = includeAccount ? item.User.UserName : null, item.Name, item.Publisher, item.ProjectUrl,
                item.RedirectUri, item.Scopes, item.TargetClientId, CurrentScopes = (DesktopScope?)item.Application!.Scopes, item.Status, ClientId = item.ApplicationId, item.CreatedAt, item.ReviewedAt, item.ReviewerId,
                item.RejectionReason, item.Application!.DisabledAt,
            })
            .ToListAsync(cancellationToken).ConfigureAwait(false);

        var items = requests.Select(item => new
        {
            id = item.Id,
            userId = item.UserId,
            account = item.Account,
            name = item.Name,
            publisher = item.Publisher,
            projectUrl = item.ProjectUrl,
            redirectUri = item.RedirectUri,
            clientId = item.ClientId ?? item.TargetClientId,
            kind = item.TargetClientId.HasValue ? "scopeChange" : "registration",
            currentScope = item.CurrentScopes.HasValue ? DesktopProtocol.FormatScope(item.CurrentScopes.Value) : null,
            scope = DesktopProtocol.FormatScope(item.Scopes),
            status = item.DisabledAt.HasValue ? "disabled"
                : item.Status == ReviewStatus.PendingProfileRegistration ? "pending" : item.Status.ToString().ToLowerInvariant(),
            createdAt = item.CreatedAt,
            reviewedAt = item.ReviewedAt,
            reviewerId = item.ReviewerId,
            rejectionReason = item.RejectionReason,
            disabledAt = item.DisabledAt,
        });
        return page is null ? items : new { items = items.Take(ReviewPageSize), hasNext = requests.Count > ReviewPageSize };
    }

    private static (DesktopApplicationRequest? Details, string? Error) Normalize(RegisterDesktopApplication request)
    {
        if (string.IsNullOrWhiteSpace(request.Name) || string.IsNullOrWhiteSpace(request.Publisher)
            || !Uri.TryCreate(request.ProjectUrl.Trim(), UriKind.Absolute, out Uri? project)
            || project.Scheme != Uri.UriSchemeHttps || project.UserInfo.Length != 0 || string.IsNullOrEmpty(project.Host)
            || !DesktopProtocol.TryParseScope(request.Scope, out DesktopScope scopes))
        {
            return (null, "invalidRequest");
        }

        if (!DesktopProtocol.TryGetRegisteredRedirect(request.RedirectUri, requireLoopbackPort: false, out string redirect))
        {
            return (null, "desktopInvalidRedirect");
        }

        return (new()
        {
            Name = request.Name.Trim(),
            Publisher = request.Publisher.Trim(),
            ProjectUrl = request.ProjectUrl.Trim(),
            RedirectUri = redirect,
            Scopes = scopes,
        }, null);
    }

    private static DesktopApplication CreateApplication(DesktopApplicationRequest request)
    {
        return new()
        {
            Id = Guid.NewGuid(),
            Name = request.Name,
            Publisher = request.Publisher,
            ProjectUrl = request.ProjectUrl,
            RedirectUri = request.RedirectUri,
            Scopes = request.Scopes,
            SubjectKey = DesktopProtocol.NewSecret(),
            CreatedAt = DateTime.UtcNow,
        };
    }

    private Task<int?> GetOwnerIdAsync(Guid clientId, CancellationToken cancellationToken)
    {
        return database.DesktopApplicationRequests.Where(item => item.ApplicationId == clientId)
            .Select(item => (int?)item.UserId).SingleOrDefaultAsync(cancellationToken);
    }

    private Task LockApplicationAsync(Guid clientId, CancellationToken cancellationToken)
    {
        return database.DesktopApplications.Where(app => app.Id == clientId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(app => app.Scopes, app => app.Scopes), cancellationToken);
    }

    private async Task DisableAndCloseRequestsAsync(Guid clientId, int actorId, CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        await database.DesktopApplications.Where(app => app.Id == clientId && app.DisabledAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(app => app.DisabledAt, now), cancellationToken).ConfigureAwait(false);
        await database.DesktopApplicationRequests.Where(item => item.TargetClientId == clientId && item.Status == ReviewStatus.Pending)
            .ExecuteUpdateAsync(setters => setters.SetProperty(item => item.Status, ReviewStatus.Revoked)
                .SetProperty(item => item.ReviewerId, actorId).SetProperty(item => item.ReviewedAt, now), cancellationToken).ConfigureAwait(false);
    }

    private async Task<(int Status, Guid? Id, string? Error)> SaveRequestAsync(
        int userId, Guid submissionId, DesktopApplicationRequest details, Guid? target, CancellationToken cancellationToken)
    {
        using var transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (await passports.LoadAccountForUpdateAsync(userId).ConfigureAwait(false) is not { IsLicensedDeveloper: true })
        {
            return (StatusCodes.Status403Forbidden, null, null);
        }

        DesktopApplicationRequest? prior = await database.DesktopApplicationRequests.AsNoTracking()
            .SingleOrDefaultAsync(item => item.UserId == userId && item.SubmissionId == submissionId, cancellationToken).ConfigureAwait(false);
        if (prior is not null)
        {
            bool sameRegistration = prior.Name == details.Name && prior.Publisher == details.Publisher
                && prior.ProjectUrl == details.ProjectUrl && prior.RedirectUri == details.RedirectUri;
            bool sameRequest = prior.TargetClientId == target && prior.Scopes == details.Scopes && (target.HasValue || sameRegistration);
            return sameRequest ? (StatusCodes.Status200OK, prior.Id, null) : (StatusCodes.Status409Conflict, null, null);
        }

        if (target.HasValue)
        {
            DesktopApplication? application = await database.DesktopApplicationRequests
                .Where(item => item.UserId == userId && item.ApplicationId == target)
                .Select(item => item.Application).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
            if (application is null)
            {
                return (StatusCodes.Status404NotFound, null, null);
            }

            if (application.DisabledAt.HasValue || (application.Scopes & details.Scopes) != 0 ||
                await database.DesktopApplicationRequests.AnyAsync(item => item.TargetClientId == target && item.Status == ReviewStatus.Pending, cancellationToken).ConfigureAwait(false))
            {
                return (StatusCodes.Status409Conflict, null, "reviewConflict");
            }

            details.TargetClientId = target;
            details.Name = application.Name;
            details.Publisher = application.Publisher;
            details.ProjectUrl = application.ProjectUrl;
            details.RedirectUri = application.RedirectUri;
        }

        // Keep the count and insertion under the same owner lock as approval and revocation.
        int pending = await database.DesktopApplicationRequests
            .Where(item => item.UserId == userId && (item.Status == ReviewStatus.Pending || item.Status == ReviewStatus.PendingProfileRegistration))
            .Take(MaxPendingRequests).CountAsync(cancellationToken).ConfigureAwait(false);
        if (pending == MaxPendingRequests)
        {
            return (StatusCodes.Status409Conflict, null, "desktopPendingLimit");
        }

        // Scope changes already require an exact scope match on older servers. Registrations did not.
        if (!target.HasValue && details.Scopes.HasFlag(DesktopScope.Profile))
        {
            details.Status = ReviewStatus.PendingProfileRegistration;
        }

        details.Id = Guid.NewGuid();
        details.SubmissionId = submissionId;
        details.UserId = userId;
        details.CreatedAt = DateTime.UtcNow;
        database.DesktopApplicationRequests.Add(details);
        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return (StatusCodes.Status201Created, details.Id, null);
    }
}
