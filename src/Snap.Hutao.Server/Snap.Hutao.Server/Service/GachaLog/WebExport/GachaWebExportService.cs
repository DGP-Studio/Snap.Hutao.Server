// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.GachaLog.WebExport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Turnstile;
using System.Globalization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public sealed class GachaWebExportService
{
    private readonly AppDbContext context;
    private readonly GachaBackupService backups;
    private readonly ILookupNormalizer normalizer;
    private readonly IExportVerificationStore store;
    private readonly IGachaExportMailer mailer;
    private readonly TurnstileService turnstile;
    private readonly AppOptions options;

    public GachaWebExportService(AppDbContext context, ILookupNormalizer normalizer, IExportVerificationStore store, IGachaExportMailer mailer, TurnstileService turnstile, AppOptions options)
    {
        this.context = context;
        backups = new(context);
        this.normalizer = normalizer;
        this.store = store;
        this.mailer = mailer;
        this.turnstile = turnstile;
        this.options = options;
    }

    public async Task<string> SendCodeAsync(string email, string turnstileToken, string ip, CancellationToken cancellationToken)
    {
        if (!options.IsGachaWebExportAvailable)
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
        int retryAfter = await store.ReserveSendAsync(normalizedEmail, ip, requestId, ExportSecurity.HashCode(options.GetTurnstileOptions().SecretKey, requestId, code), identity).ConfigureAwait(false);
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
        ExportIdentity? identity = await store.ConsumeCodeAsync(requestId, ExportSecurity.HashCode(options.GetTurnstileOptions().SecretKey, requestId, code), ip).ConfigureAwait(false);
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
        return backups.GetEntriesAsync(identity.UserId, identity.NormalizedUserName, cancellationToken);
    }

    public Task<UigfExport> ExportAsync(ExportIdentity identity, string[] uids, CancellationToken cancellationToken)
    {
        return backups.ExportAsync(identity.UserId, identity.NormalizedUserName, uids, cancellationToken);
    }

    public async Task LogoutAsync(string? token)
    {
        if (ExportSecurity.IsToken(token))
        {
            await store.DeleteSessionAsync(ExportSecurity.Hash(token!)).ConfigureAwait(false);
        }
    }

    private static WebExportException Unauthorized()
    {
        return new(401, ReturnCode.LoginFail, "导出验证已失效，请重新验证邮箱。");
    }

    private Task<bool> UserExistsAsync(ExportIdentity identity, CancellationToken cancellationToken)
    {
        return context.Users.AsNoTracking().AnyAsync(user => user.Id == identity.UserId && user.NormalizedUserName == identity.NormalizedUserName, cancellationToken);
    }
}
