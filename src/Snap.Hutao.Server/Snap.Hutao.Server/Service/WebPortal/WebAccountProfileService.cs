// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using MySqlConnector;
using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.Turnstile;
using System.Globalization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebAccountProfileService
{
    private readonly AppDbContext db;
    private readonly UserManager<HutaoUser> users;
    private readonly PassportService passports;
    private readonly WebAccountCodeStore codes;
    private readonly WebAccountCodeDelivery delivery;
    private readonly TurnstileService turnstile;
    private readonly AppOptions options;

    public WebAccountProfileService(AppDbContext db, UserManager<HutaoUser> users, PassportService passports, WebAccountCodeStore codes,
        WebAccountCodeDelivery delivery, TurnstileService turnstile, AppOptions options)
    {
        this.db = db;
        this.users = users;
        this.passports = passports;
        this.codes = codes;
        this.delivery = delivery;
        this.turnstile = turnstile;
        this.options = options;
    }

    internal async Task<object> ReadAsync(HutaoUser user, CancellationToken cancellationToken)
    {
        var bindings = await db.OAuthBindIdentities.Where(binding => binding.UserId == user.Id)
            .Select(binding => new { binding.ProviderKind, binding.Id, binding.DisplayName }).ToListAsync(cancellationToken).ConfigureAwait(false);
        var github = bindings.SingleOrDefault(binding => binding.ProviderKind == OAuthProviderKind.Github);
        var discord = bindings.SingleOrDefault(binding => binding.ProviderKind == OAuthProviderKind.Discord);
        return new
        {
            email = user.UserName,
            emailVerified = IsEmailVerified(user),
            hasPassword = user.PasswordHash is not null,
            discordLinked = discord is not null,
            discordAccount = discord is null ? null : new { bindingId = discord.Id.ToString(CultureInfo.InvariantCulture), username = discord.DisplayName },
            githubLinked = github is not null,
            githubAccount = github is null ? null : new { bindingId = github.Id.ToString(CultureInfo.InvariantCulture), username = github.DisplayName },
        };
    }

    internal async Task<DesktopProfileResponse> ReadDesktopAsync(HutaoUser user, CancellationToken cancellationToken)
    {
        string? github = await db.OAuthBindIdentities
            .Where(binding => binding.UserId == user.Id && binding.ProviderKind == OAuthProviderKind.Github)
            .Select(binding => binding.DisplayName)
            .SingleOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);
        return new()
        {
            Email = user.UserName,
            EmailVerified = IsEmailVerified(user),
            GithubAccount = github is null ? null : new() { Username = github },
        };
    }

    internal Task<bool> TryUnlinkAsync(HutaoUser user, OAuthProviderKind kind, long bindingId, CancellationToken cancellationToken)
    {
        return db.TryRemoveOAuthBindingAsync(user.Id, kind, bindingId, cancellationToken);
    }

    internal async Task<WebAccountResult> SendAnonymousCodeAsync(HttpContext context, WebAccountCodeRequest request, WebAccountCodePurpose purpose)
    {
        if (string.IsNullOrEmpty(request.Email))
        {
            return InvalidRequest();
        }

        string ip = GetClientIp(context);
        if (await codes.IsRequestRateLimitedAsync(purpose, ip).ConfigureAwait(false))
        {
            return RateLimited();
        }

        if (!await turnstile.VerifyAsync(request.TurnstileToken, purpose == WebAccountCodePurpose.Register ? TurnstileService.RegisterAction : TurnstileService.PasswordResetAction, context.RequestAborted).ConfigureAwait(false))
        {
            return new() { Status = StatusCodes.Status400BadRequest, Error = "captchaFailed" };
        }

        string normalizedEmail = users.NormalizeName(request.Email);
        HutaoUser? user = await FindByEmailAsync(normalizedEmail).ConfigureAwait(false);
        string? address = purpose == WebAccountCodePurpose.Register ? (user is null ? request.Email : null) : user?.UserName;
        return await SendAsync(purpose, normalizedEmail, address,
            Scope(purpose, user, normalizedEmail), ip, request.Locale).ConfigureAwait(false);
    }

    internal Task<WebAccountResult?> VerifyRegistrationAsync(HttpContext context, string email, WebEmailCode verification)
    {
        const WebAccountCodePurpose purpose = WebAccountCodePurpose.Register;
        return ConsumeAsync(context, purpose, (verification, Scope(purpose, null, users.NormalizeName(email))));
    }

    internal async Task<WebAccountResult> RegisterPasswordAsync(HttpContext context, WebPasswordRegistration request)
    {
        if (await VerifyRegistrationAsync(context, request.Email, request.Verification).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        try
        {
            var result = await passports.CreateAccountAsync(request.Email, request.Password, null).ConfigureAwait(false);
            if (result.User is null)
            {
                return result.Result.Errors.Any(error => error.Code.StartsWith("Password", StringComparison.Ordinal))
                    ? new() { Status = StatusCodes.Status400BadRequest, Error = "invalidNewPassword" }
                    : EmailUnavailable();
            }

            await WebPortalAuthentication.SignInAsync(context, result.User).ConfigureAwait(false);
            return new();
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlException { Number: 1062 })
        {
            return EmailUnavailable();
        }
    }

    internal async Task<WebAccountResult> SendProfileCodeAsync(HttpContext context, HutaoUser user, WebAccountCodeRequest request)
    {
        WebAccountCodePurpose? purpose = request.Purpose switch
        {
            "verifyEmail" => WebAccountCodePurpose.VerifyEmail,
            "changeEmailCurrent" => WebAccountCodePurpose.ChangeEmailCurrent,
            "changeEmailNew" => WebAccountCodePurpose.ChangeEmailNew,
            "setPassword" when user.PasswordHash is null => WebAccountCodePurpose.SetPassword,
            _ => null,
        };
        string? address = purpose == WebAccountCodePurpose.ChangeEmailNew ? request.Email : user.UserName;
        if (purpose is null || string.IsNullOrEmpty(address))
        {
            return InvalidRequest();
        }

        string ip = GetClientIp(context);
        if (await codes.IsRequestRateLimitedAsync(purpose.Value, ip).ConfigureAwait(false))
        {
            return RateLimited();
        }

        string normalizedEmail = users.NormalizeName(address);
        if (purpose == WebAccountCodePurpose.ChangeEmailNew
            && (normalizedEmail == user.NormalizedUserName || await FindByEmailAsync(normalizedEmail).ConfigureAwait(false) is not null))
        {
            return EmailUnavailable();
        }

        return await SendAsync(purpose.Value, normalizedEmail, address, Scope(purpose.Value, user, normalizedEmail), ip, request.Locale).ConfigureAwait(false);
    }

    internal async Task<WebAccountResult> ConfirmEmailAsync(HttpContext context, HutaoUser account, WebEmailCode proof)
    {
        string scope = Scope(WebAccountCodePurpose.VerifyEmail, account, account.NormalizedUserName!);
        if (await ConsumeAsync(context, WebAccountCodePurpose.VerifyEmail, (proof, scope)).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        using var transaction = await db.Database.BeginTransactionAsync().ConfigureAwait(false);
        if (await ReloadAccountAsync(account).ConfigureAwait(false) is not { } user
            || !(await passports.ConfirmEmailAsync(user).ConfigureAwait(false)).Succeeded)
        {
            return InvalidCode();
        }

        await transaction.CommitAsync().ConfigureAwait(false);
        return new();
    }

    internal async Task<WebAccountResult> ChangeEmailAsync(HttpContext context, HutaoUser account, WebEmailChange request)
    {
        string oldName = account.NormalizedUserName!;
        string newName = users.NormalizeName(request.Email);
        if (oldName == newName)
        {
            return EmailUnavailable();
        }

        if (await ConsumeAsync(context, WebAccountCodePurpose.ChangeEmailCurrent,
            (request.CurrentEmail, Scope(WebAccountCodePurpose.ChangeEmailCurrent, account, oldName)),
            (request.NewEmail, Scope(WebAccountCodePurpose.ChangeEmailNew, account, newName))).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        try
        {
            using var transaction = await db.Database.BeginTransactionAsync().ConfigureAwait(false);
            if (await ReloadAccountAsync(account).ConfigureAwait(false) is not { } user)
            {
                return InvalidCode();
            }

            if (await FindByEmailAsync(newName).ConfigureAwait(false) is not null
                || !(await passports.ChangeEmailAsync(user, request.Email).ConfigureAwait(false)).Succeeded)
            {
                return EmailUnavailable();
            }

            // Legacy codes are address-scoped. Clear them before the new binding is visible,
            // then finish the transaction even if the browser has disconnected.
            context.RequestAborted.ThrowIfCancellationRequested();
            await codes.ClearDesktopCodesAsync(oldName, newName).ConfigureAwait(false);
            await transaction.CommitAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlException { Number: 1062 })
        {
            return EmailUnavailable();
        }

        return new();
    }

    internal async Task<WebAccountResult> ChangePasswordAsync(HttpContext context, HutaoUser account, WebPasswordChange request)
    {
        if (account.PasswordHash is null)
        {
            if (request.Verification is null || request.CurrentPassword is not null)
            {
                return InvalidRequest();
            }

            string scope = Scope(WebAccountCodePurpose.SetPassword, account, account.NormalizedUserName!);
            if (await ConsumeAsync(context, WebAccountCodePurpose.SetPassword, (request.Verification, scope)).ConfigureAwait(false) is { } error)
            {
                return error;
            }

            return await UpdatePasswordAsync(account, request.Password, currentPassword: null).ConfigureAwait(false);
        }

        if (string.IsNullOrEmpty(request.CurrentPassword) || request.Verification is not null)
        {
            return InvalidRequest();
        }

        if (await codes.IsPasswordChangeRateLimitedAsync(account.Id).ConfigureAwait(false))
        {
            return RateLimited();
        }

        return await UpdatePasswordAsync(account, request.Password, request.CurrentPassword).ConfigureAwait(false);
    }

    internal async Task<WebAccountResult> ResetPasswordAsync(HttpContext context, WebPasswordChange request)
    {
        if (string.IsNullOrEmpty(request.Email) || request.Verification is null)
        {
            return InvalidRequest();
        }

        if (await codes.IsRequestRateLimitedAsync(WebAccountCodePurpose.ResetPassword, GetClientIp(context)).ConfigureAwait(false))
        {
            return RateLimited();
        }

        string normalizedEmail = users.NormalizeName(request.Email);
        HutaoUser? account = await FindByEmailAsync(normalizedEmail).ConfigureAwait(false);
        string scope = Scope(WebAccountCodePurpose.ResetPassword, account, normalizedEmail);
        if (await ConsumeAsync(context, WebAccountCodePurpose.ResetPassword, (request.Verification, scope)).ConfigureAwait(false) is { } error)
        {
            return error;
        }

        return account is null
            ? InvalidCode()
            : await UpdatePasswordAsync(account, request.Password, currentPassword: null).ConfigureAwait(false);
    }

    private static WebAccountResult InvalidRequest()
    {
        return new() { Status = StatusCodes.Status400BadRequest, Error = "invalidRequest" };
    }

    private static WebAccountResult InvalidCode()
    {
        return new() { Status = StatusCodes.Status400BadRequest, Error = "invalidAccountCode" };
    }

    private static WebAccountResult EmailUnavailable()
    {
        return new() { Status = StatusCodes.Status409Conflict, Error = "emailUnavailable" };
    }

    private static WebAccountResult RateLimited(int retryAfter = WebAccountCodeStore.ResendSeconds)
    {
        return new() { Status = StatusCodes.Status429TooManyRequests, Error = "rateLimited", RetryAfter = retryAfter };
    }

    private static string Scope(WebAccountCodePurpose purpose, HutaoUser? user, string normalizedEmail)
    {
        return JsonSerializer.Serialize(new { purpose, id = user?.Id, name = user?.NormalizedUserName, stamp = user?.SecurityStamp, normalizedEmail });
    }

    private bool IsEmailVerified(HutaoUser user)
    {
        return user.EmailConfirmed
            && !string.IsNullOrEmpty(user.Email)
            && string.Equals(users.NormalizeName(user.Email), user.NormalizedUserName, StringComparison.Ordinal);
    }

    private Task<HutaoUser?> FindByEmailAsync(string normalizedEmail)
    {
        return db.Users.AsNoTracking().SingleOrDefaultAsync(user => user.NormalizedUserName == normalizedEmail);
    }

    private async Task<HutaoUser?> ReloadAccountAsync(HutaoUser account)
    {
        // Authentication may have tracked this row before the account lock was acquired.
        string? stamp = account.SecurityStamp;
        string? name = account.NormalizedUserName;
        HutaoUser? user = await passports.LoadAccountForUpdateAsync(account.Id).ConfigureAwait(false);
        return user is not null && user.SecurityStamp == stamp && user.NormalizedUserName == name ? user : null;
    }

    private async Task<WebAccountResult> UpdatePasswordAsync(HutaoUser account, string password, string? currentPassword)
    {
        using var transaction = await db.Database.BeginTransactionAsync().ConfigureAwait(false);
        if (await ReloadAccountAsync(account).ConfigureAwait(false) is not { } user)
        {
            return InvalidCode();
        }

        if (currentPassword is not null && string.Equals(currentPassword, password, StringComparison.Ordinal))
        {
            return new() { Status = StatusCodes.Status400BadRequest, Error = "samePassword" };
        }

        IdentityResult result = await passports.ChangePasswordAsync(user, password, currentPassword, mailboxVerified: currentPassword is null).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            return new()
            {
                Status = StatusCodes.Status400BadRequest,
                Error = result.Errors.Any(error => error.Code == nameof(IdentityErrorDescriber.PasswordMismatch))
                    ? "wrongCurrentPassword"
                    : "invalidNewPassword",
            };
        }

        await transaction.CommitAsync().ConfigureAwait(false);
        return new();
    }

    private async Task<WebAccountResult> SendAsync(WebAccountCodePurpose purpose, string normalizedEmail, string? address,
        string scope, string ip, string? locale)
    {
        string requestId = Guid.NewGuid().ToString("N");
        string code = RandomNumberGenerator.GetInt32(100_000_000).ToString("D8", CultureInfo.InvariantCulture);
        int? retryAfter = await delivery.QueueAsync(purpose, normalizedEmail, ip, address, code, scope, requestId,
            locale?.StartsWith("zh", StringComparison.OrdinalIgnoreCase) == true).ConfigureAwait(false);
        if (retryAfter is null)
        {
            return new() { Status = StatusCodes.Status503ServiceUnavailable, Error = "unavailable" };
        }

        if (retryAfter > 0)
        {
            return RateLimited(retryAfter.Value);
        }

        return new() { Status = StatusCodes.Status202Accepted, RequestId = requestId, RetryAfter = WebAccountCodeStore.ResendSeconds };
    }

    private async Task<WebAccountResult?> ConsumeAsync(HttpContext context, WebAccountCodePurpose purpose, params (WebEmailCode Verification, string Scope)[] proofs)
    {
        return await codes.ConsumeAsync(purpose, GetClientIp(context), proofs).ConfigureAwait(false) switch
        {
            1 => null,
            -1 => RateLimited(),
            _ => InvalidCode(),
        };
    }

    private string GetClientIp(HttpContext context)
    {
        return ClientIpAddress.Resolve(context, options.WebPortal.TrustedProxies);
    }
}
