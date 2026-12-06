// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using MySqlConnector;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Service.Authorization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class AccountEmailRecoveryService
{
    internal const string Pending = "pending";
    private const string MailFailed = "mailFailed";
    private const int LifetimeSeconds = 30 * 60;
    private const int ResendSeconds = 60;

    private readonly AppDbContext db;
    private readonly UserManager<HutaoUser> users;
    private readonly PassportService passport;
    private readonly IAccountRecoveryMailer mail;
    private readonly IServiceProvider services;
    private readonly ILogger<AccountEmailRecoveryService> logger;

    public AccountEmailRecoveryService(AppDbContext db, UserManager<HutaoUser> users, PassportService passport, IAccountRecoveryMailer mail, IServiceProvider services, ILogger<AccountEmailRecoveryService> logger)
    {
        this.db = db;
        this.users = users;
        this.passport = passport;
        this.mail = mail;
        this.services = services;
        this.logger = logger;
    }

    public async Task<AccountManagementResult> SendAsync(int actorId, int userId, EmailRecoveryRequest? request, Guid? revision, string confirmationPage, CancellationToken cancellationToken)
    {
        string address;
        string code = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        Guid nextRevision = Guid.NewGuid();
        using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false))
        {
            await db.LockAccountAsync(userId).ConfigureAwait(false);
            HutaoUser? user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId, cancellationToken).ConfigureAwait(false);
            if (user is null)
            {
                return AccountManagementResult.NotFound;
            }

            if (user.IsMaintainer)
            {
                return AccountManagementResult.Forbidden;
            }

            if (user.UserName is null || user.NormalizedUserName is null)
            {
                return AccountManagementResult.Invalid;
            }

            AccountEmailRecovery? recovery = await db.AccountEmailRecoveries.FindAsync([userId], cancellationToken).ConfigureAwait(false);
            if (recovery?.Revision != revision)
            {
                return AccountManagementResult.Conflict;
            }

            if (request is null)
            {
                if (recovery?.Address is not { } previousAddress || recovery.Status is not (Pending or MailFailed)
                    || !MatchesAccount(recovery, user))
                {
                    return AccountManagementResult.Conflict;
                }

                address = previousAddress;
            }
            else
            {
                if (!string.Equals(request.CurrentAddress, user.UserName, StringComparison.Ordinal))
                {
                    return AccountManagementResult.Conflict;
                }

                address = request.Address.Trim();
            }

            string? allowedCharacters = users.Options.User.AllowedUserNameCharacters;
            if (!string.IsNullOrEmpty(allowedCharacters) && address.Any(character => !allowedCharacters.Contains(character)))
            {
                return AccountManagementResult.Invalid;
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (recovery is { Status: Pending } && recovery.ExpiresAt > now)
            {
                if (request is not null)
                {
                    return AccountManagementResult.Conflict;
                }

                if (now < recovery.ExpiresAt - LifetimeSeconds + ResendSeconds)
                {
                    return AccountManagementResult.RateLimited;
                }
            }

            if (await users.FindByNameAsync(address).ConfigureAwait(false) is not null)
            {
                return AccountManagementResult.EmailInUse;
            }

            if (recovery is null)
            {
                recovery = new() { UserId = userId };
                db.AccountEmailRecoveries.Add(recovery);
            }

            recovery.ActorId = actorId;
            recovery.Address = address;
            recovery.OriginalName = user.NormalizedUserName;
            recovery.SecurityStamp = user.SecurityStamp;
            recovery.TokenHash = HashCode(code);
            recovery.ExpiresAt = now + LifetimeSeconds;
            recovery.Revision = nextRevision;
            recovery.Status = Pending;
            AddAudit(userId, actorId, request is null ? "emailResent" : "emailRequested", request?.Reason.Trim() ?? string.Empty);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        }

        try
        {
            await mail.SendEmailRecoveryAsync(address, confirmationPage + "#" + code, code).ConfigureAwait(false);
            return AccountManagementResult.Success;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Account recovery mail failed ({ExceptionType})", exception.GetType().Name);
            return await MarkMailFailedAsync(actorId, userId, nextRevision).ConfigureAwait(false);
        }
    }

    public async Task<AccountManagementResult> CancelAsync(int actorId, int userId, Guid revision, CancellationToken cancellationToken)
    {
        using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await db.LockAccountAsync(userId).ConfigureAwait(false);
        AccountEmailRecovery? recovery = await db.AccountEmailRecoveries.FindAsync([userId], cancellationToken).ConfigureAwait(false);
        if (recovery?.Revision != revision || recovery.Status is not (Pending or MailFailed))
        {
            return AccountManagementResult.Conflict;
        }

        ClearRequest(recovery, "cancelled");
        AddAudit(userId, actorId, "emailCancelled", string.Empty);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return AccountManagementResult.Success;
    }

    public async Task<AccountManagementResult> ConfirmAsync(string code, CancellationToken cancellationToken)
    {
        string hash = HashCode(code.ToUpperInvariant());
        int? userId = await db.AccountEmailRecoveries.AsNoTracking().Where(item => item.TokenHash == hash)
            .Select(item => (int?)item.UserId).SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (userId is null)
        {
            return AccountManagementResult.Invalid;
        }

        string oldAddress;
        try
        {
            using var transaction = await db.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await db.LockAccountAsync(userId.Value).ConfigureAwait(false);
            AccountEmailRecovery? recovery = await db.AccountEmailRecoveries.FindAsync([userId.Value], cancellationToken).ConfigureAwait(false);
            HutaoUser? user = await db.Users.SingleOrDefaultAsync(candidate => candidate.Id == userId.Value, cancellationToken).ConfigureAwait(false);
            if (recovery is null || user?.UserName is null || user.IsMaintainer || !MatchesAccount(recovery, user)
                || recovery.Status != Pending || recovery.ExpiresAt <= DateTimeOffset.UtcNow.ToUnixTimeSeconds()
                || !string.Equals(recovery.TokenHash, hash, StringComparison.Ordinal) || recovery.Address is not { } address
                || !await db.Users.AnyAsync(candidate => candidate.Id == recovery.ActorId && candidate.IsMaintainer, cancellationToken).ConfigureAwait(false))
            {
                return AccountManagementResult.Invalid;
            }

            if (await users.FindByNameAsync(address).ConfigureAwait(false) is not null)
            {
                return AccountManagementResult.EmailInUse;
            }

            oldAddress = user.UserName;
            string oldNormalizedName = user.NormalizedUserName!;
            user.Email = address;
            user.EmailConfirmed = true;

            // Identity updates both normalized names and the security stamp.
            IdentityResult updated = await users.SetUserNameAsync(user, address).ConfigureAwait(false);
            if (!updated.Succeeded)
            {
                return updated.Errors.Any(error => error.Code == "DuplicateUserName")
                    ? AccountManagementResult.EmailInUse
                    : AccountManagementResult.Conflict;
            }

            if (!await db.RegistrationRecords.AnyAsync(item => item.UserName == address, cancellationToken).ConfigureAwait(false))
            {
                db.RegistrationRecords.Add(new() { UserName = address });
            }

            await passport.RevokeAllUserTokensAsync(user.Id).ConfigureAwait(false);
            ClearRequest(recovery, "completed");
            AddAudit(user.Id, recovery.ActorId, "emailCompleted", string.Empty);
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();

            // Clear address-scoped codes before the new binding becomes visible.
            // Once cleanup starts, finish the commit even if the caller disconnects.
            PassportVerificationService verification = services.GetRequiredService<PassportVerificationService>();
            await verification.InvalidateEmailCodesAsync(oldNormalizedName, user.NormalizedUserName!).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlException { Number: 1062 })
        {
            return AccountManagementResult.EmailInUse;
        }

        try
        {
            await mail.SendEmailChangedNoticeAsync(oldAddress).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogWarning("Account recovery notice failed ({ExceptionType})", exception.GetType().Name);
        }

        return AccountManagementResult.Success;
    }

    private static string HashCode(string code)
    {
        return Convert.ToHexString(SHA256.HashData(Convert.FromHexString(code)));
    }

    private static bool MatchesAccount(AccountEmailRecovery recovery, HutaoUser user)
    {
        return string.Equals(recovery.OriginalName, user.NormalizedUserName, StringComparison.Ordinal)
            && string.Equals(recovery.SecurityStamp, user.SecurityStamp, StringComparison.Ordinal);
    }

    private static void ClearRequest(AccountEmailRecovery recovery, string status)
    {
        recovery.Revision = Guid.NewGuid();
        recovery.Status = status;
        recovery.Address = null;
        recovery.OriginalName = null;
        recovery.SecurityStamp = null;
        recovery.TokenHash = null;
    }

    private void AddAudit(int userId, int actorId, string action, string reason)
    {
        db.AccountManagementAudits.Add(new()
        {
            UserId = userId,
            ActorId = actorId,
            Action = action,
            Reason = reason,
            CreatedAt = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        });
    }

    private async Task<AccountManagementResult> MarkMailFailedAsync(int actorId, int userId, Guid revision)
    {
        using var transaction = await db.Database.BeginTransactionAsync().ConfigureAwait(false);
        await db.LockAccountAsync(userId).ConfigureAwait(false);
        db.ChangeTracker.Clear();
        AccountEmailRecovery? recovery = await db.AccountEmailRecoveries.FindAsync(userId).ConfigureAwait(false);
        if (recovery?.Revision != revision)
        {
            return recovery?.Status == "completed" ? AccountManagementResult.Success : AccountManagementResult.Conflict;
        }

        recovery.Revision = Guid.NewGuid();
        recovery.Status = MailFailed;
        recovery.TokenHash = null;
        AddAudit(userId, actorId, "emailMailFailed", string.Empty);
        await db.SaveChangesAsync().ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return AccountManagementResult.MailFailed;
    }
}
