// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Github;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.Discord;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.WebPortal;
using System.Data;

namespace Snap.Hutao.Server.Service.Github;

// Scoped
public class GithubService : IOAuthProvider
{
    private const string BindingOwnedByAnotherPassport = "当前 GitHub 账号已绑定其他的胡桃通行证 | The current GitHub account is already bound to another Snap Hutao Passport";
    private const string PassportAlreadyLinked = "当前胡桃通行证已绑定其他 GitHub 账号，请先解除旧绑定 | Unlink the existing GitHub account before linking another one";

    private readonly GithubApiService githubApiService;
    private readonly PassportService passportService;
    private readonly IServiceProvider serviceProvider;
    private readonly GithubOptions githubOptions;
    private readonly AppDbContext appDbContext;
    private readonly UserManager<HutaoUser> userManager;

    public GithubService(IServiceProvider serviceProvider)
    {
        githubApiService = serviceProvider.GetRequiredService<GithubApiService>();
        passportService = serviceProvider.GetRequiredService<PassportService>();
        this.serviceProvider = serviceProvider;
        githubOptions = serviceProvider.GetRequiredService<AppOptions>().Github;
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        userManager = serviceProvider.GetRequiredService<UserManager<HutaoUser>>();
    }

    public Task<string> RequestAuthUrlAsync(string state, string codeChallenge, bool register)
    {
        Dictionary<string, string?> parameters = new()
        {
            ["client_id"] = githubOptions.ClientId,
            ["state"] = state,
            ["code_challenge"] = codeChallenge,
            ["code_challenge_method"] = "S256",
        };

        if (register && githubOptions.RequestEmailScope)
        {
            parameters["scope"] = "user:email";
        }

        return Task.FromResult(QueryHelpers.AddQueryString("https://github.com/login/oauth/authorize", parameters));
    }

    public async Task<bool> RefreshTokenAsync(OAuthBindIdentity identity)
    {
        GithubAccessTokenResponse? accessTokenResponse = await githubApiService.GetAccessTokenByRefreshTokenAsync(identity.RefreshToken).ConfigureAwait(false);
        if (string.IsNullOrEmpty(accessTokenResponse?.RefreshToken))
        {
            return false;
        }

        identity.RefreshToken = accessTokenResponse.RefreshToken;
        identity.ExpiresAt = (DateTimeOffset.Now + TimeSpan.FromSeconds(accessTokenResponse.RefreshTokenExpiresIn)).ToUnixTimeSeconds();

        await this.appDbContext.OAuthBindIdentities.UpdateAndSaveAsync(identity).ConfigureAwait(false);
        return true;
    }

    public async ValueTask<OAuthResult> HandleOAuthCallbackAsync(string code, OAuthBindState state)
    {
        GithubAccessTokenResponse? accessTokenResponse = await githubApiService.GetAccessTokenByCodeAsync(code, state.CodeVerifier).ConfigureAwait(false);
        if (string.IsNullOrEmpty(accessTokenResponse?.AccessToken))
        {
            return OAuthResult.Fail("获取 AccessToken 失败 | Failed to get AccessToken");
        }

        GithubUserResponse? userResponse = await githubApiService.GetUserInfoByAccessTokenAsync(accessTokenResponse.AccessToken).ConfigureAwait(false);
        if (userResponse is null || string.IsNullOrWhiteSpace(userResponse.Login) ||
            string.IsNullOrWhiteSpace(userResponse.NodeId) || userResponse.NodeId.Length > 255)
        {
            return OAuthResult.Fail("获取 GitHub 用户信息失败 | Failed to get GitHub user information");
        }

        IQueryable<OAuthBindIdentity> identities = GetGithubBindings(userResponse.NodeId);
        if (state.UserId is -1)
        {
            OAuthBindIdentity? identity = await identities.AsNoTracking().SingleOrDefaultAsync().ConfigureAwait(false);
            if (state.Register && state.RegistrationEmail is { } registrationEmail && githubOptions.RegistrationEnabled)
            {
                if (identity is not null)
                {
                    return OAuthResult.Fail("该 GitHub 账号已绑定胡桃通行证，请使用登录功能 | The GitHub account is already linked. Use sign-in instead.");
                }

                return await RegisterAsync(userResponse, accessTokenResponse, state.DeviceInfo, identities, registrationEmail).ConfigureAwait(false);
            }

            if (identity is not null)
            {
                return await CompleteGithubSignInAsync(identity, state.DeviceInfo).ConfigureAwait(false);
            }

            return OAuthResult.Fail("当前 GitHub 账号未绑定胡桃通行证 | The current GitHub account is not bound to Snap Hutao Passport");
        }

        return await BindAsync(state.UserId, state.CredentialVersion, userResponse, accessTokenResponse, identities).ConfigureAwait(false);
    }

    public async Task<(HutaoUser? User, WebGithubPasswordLink? Link, string? Error, string? RequestEmailFor)> AuthenticateWebAsync(string code, string verifier, string? expectedNodeId)
    {
        GithubAccessTokenResponse? token = await githubApiService.GetAccessTokenByCodeAsync(code, verifier).ConfigureAwait(false);
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            return (null, null, "failed", null);
        }

        GithubUserResponse? remote = await githubApiService.GetUserInfoByAccessTokenAsync(token.AccessToken).ConfigureAwait(false);
        if (remote is null || string.IsNullOrWhiteSpace(remote.Login) || string.IsNullOrWhiteSpace(remote.NodeId) || remote.NodeId.Length > 255
            || (expectedNodeId is not null && !string.Equals(expectedNodeId, remote.NodeId, StringComparison.Ordinal)))
        {
            return (null, null, "failed", null);
        }

        var bindings = GetGithubBindings(remote.NodeId);
        int? owner = await bindings.Select(binding => (int?)binding.UserId).SingleOrDefaultAsync().ConfigureAwait(false);
        if (owner.HasValue)
        {
            using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
            await appDbContext.LockAccountAsync(owner.Value).ConfigureAwait(false);
            var user = await bindings.Where(binding => binding.UserId == owner.Value).Select(binding => binding.User).SingleOrDefaultAsync().ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);
            return (user, null, user is null ? "failed" : null, null);
        }

        if (githubOptions.RequestEmailScope && expectedNodeId is null)
        {
            return (null, null, null, remote.NodeId);
        }

        string? email = await githubApiService.GetVerifiedPrimaryEmailAsync(token.AccessToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(email) || email.Length > 254 || !new EmailAddressAttribute().IsValid(email)
            || email.EndsWith("@users.noreply.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return (null, null, "emailRequired", null);
        }

        OAuthBindIdentity identity = CreateBinding(remote, token);
        if (await userManager.FindByNameAsync(email).ConfigureAwait(false) is { } existing)
        {
            if (existing.PasswordHash is null || await appDbContext.OAuthBindIdentities.AnyAsync(binding =>
                binding.UserId == existing.Id && binding.ProviderKind == OAuthProviderKind.Github).ConfigureAwait(false))
            {
                return (null, null, "signInToLink", null);
            }

            identity.UserId = existing.Id;
            return (null, new()
            {
                Email = existing.UserName!,
                CredentialVersion = PassportService.HashCredentialStamp(existing.SecurityStamp ?? string.Empty),
                Identity = identity,
                RequestId = Guid.NewGuid().ToString("N"),
            }, null, null);
        }

        using var creation = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);

        // Lock only the settings row. Other account lookups need no range locks.
        var policy = appDbContext.Database.IsMySql()
            ? (await appDbContext.WebGithubSettings.FromSqlRaw("SELECT * FROM web_github_settings WHERE Id = 1 FOR SHARE")
                .AsNoTracking().ToListAsync().ConfigureAwait(false)).Single()
            : await appDbContext.WebGithubSettings.AsNoTracking().SingleAsync(row => row.Id == 1).ConfigureAwait(false);
        bool? enabled = policy.Enabled;
        if (!(enabled ?? githubOptions.RegistrationEnabled))
        {
            return (null, null, "registrationClosed", null);
        }

        try
        {
            var created = await passportService.InsertAccountAsync(email, null, identity).ConfigureAwait(false);
            if (created.User is not null)
            {
                await creation.CommitAsync().ConfigureAwait(false);
            }

            return (created.User, null, created.User is null ? "failed" : null, null);
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlConnector.MySqlException { Number: 1062 })
        {
            // A concurrent registration must never implicitly link or sign in to its winner.
            return (null, null, "failed", null);
        }
    }

    public async Task<HutaoUser?> CompletePasswordLinkAsync(WebGithubPasswordLink link)
    {
        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        HutaoUser? user = await passportService.LoadAccountForUpdateAsync(link.Identity.UserId).ConfigureAwait(false);
        if (user is null || user.UserName != link.Email || PassportService.HashCredentialStamp(user.SecurityStamp ?? string.Empty) != link.CredentialVersion
            || await appDbContext.OAuthBindIdentities.AnyAsync(binding => binding.ProviderKind == OAuthProviderKind.Github
                && (binding.ProviderId == link.Identity.ProviderId || binding.UserId == user.Id)).ConfigureAwait(false))
        {
            return null;
        }

        try
        {
            await appDbContext.OAuthBindIdentities.AddAndSaveAsync(link.Identity).ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);
            return user;
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlConnector.MySqlException { Number: 1062 })
        {
            return null;
        }
    }

    public async Task<bool> BindWebAsync(string code, string verifier, HutaoUser user)
    {
        GithubAccessTokenResponse? token = await githubApiService.GetAccessTokenByCodeAsync(code, verifier).ConfigureAwait(false);
        if (string.IsNullOrEmpty(token?.AccessToken))
        {
            return false;
        }

        GithubUserResponse? githubUser = await githubApiService.GetUserInfoByAccessTokenAsync(token.AccessToken).ConfigureAwait(false);
        if (githubUser is null || string.IsNullOrWhiteSpace(githubUser.Login)
            || string.IsNullOrWhiteSpace(githubUser.NodeId) || githubUser.NodeId.Length > 255)
        {
            return false;
        }

        string credentialVersion = PassportService.HashCredentialStamp(user.SecurityStamp ?? string.Empty);
        OAuthResult result = await BindAsync(user.Id, credentialVersion, githubUser, token, GetGithubBindings(githubUser.NodeId)).ConfigureAwait(false);
        return result.IsSuccess;
    }

    public async ValueTask ProcessWorkflowRunEventAsync(WorkflowRun workflowRun)
    {
        Artifacts? artifacts = await githubApiService.GetArtifactsAsync(workflowRun.ArtifactsUrl).ConfigureAwait(false);
        Artifact? artifact = artifacts?.ArtifactList.FirstOrDefault();

        if (artifact is null)
        {
            return;
        }

        GithubWebhookResult githubMessage = new()
        {
            Filename = artifact.Name,
            MarkdownBody = $"""
                ## Snap Hutao Alpha {artifact.Name[17..]}

                [Details](<https://github.com/DGP-Studio/Snap.Hutao/actions/runs/{workflowRun.Id}>)
                [Browser Download Here](<https://github.com/DGP-Studio/Snap.Hutao/actions/runs/{workflowRun.Id}/artifacts/{artifact.Id}>)

                Author: [{workflowRun.HeadCommit.Author.Name}](<https://github.com/{workflowRun.HeadCommit.Author.Name}>)
                Commit: [`{workflowRun.HeadCommit.Id[..7]}`](https://github.com/DGP-Studio/Snap.Hutao/commit/{workflowRun.HeadCommit.Id})
                """,
            Event = GithubWebhookEvent.WorkflowRun,
        };

        await serviceProvider.GetRequiredService<DiscordService>().ReportGithubWebhookAsync(githubMessage);
    }

    public async ValueTask ProcessReleaseEventAsync(Release release)
    {
        Asset? asset = release.Assets.FirstOrDefault();
        if (asset is null)
        {
            return;
        }

        GithubWebhookResult githubMessage = new()
        {
            Filename = asset.Name,
            MarkdownBody = $"""
                ## Snap Hutao {release.Name} 已发布 / Snap Hutao Version {release.Name} is released

                [Release Page]({release.HtmlUrl})
                [Direct Download Link](<{asset.BrowserDownloadUrl}>)

                {release.Body}
                """,
            Event = GithubWebhookEvent.Release,
        };

        await serviceProvider.GetRequiredService<DiscordService>().ReportGithubWebhookAsync(githubMessage);
    }

    private static OAuthBindIdentity CreateBinding(GithubUserResponse user, GithubAccessTokenResponse token)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        return new()
        {
            ProviderKind = OAuthProviderKind.Github,
            ProviderId = user.NodeId,
            DisplayName = user.Login,
            RefreshToken = token.RefreshToken ?? string.Empty,
            CreatedAt = now.ToUnixTimeSeconds(),
            ExpiresAt = now.AddSeconds(token.RefreshTokenExpiresIn).ToUnixTimeSeconds(),
        };
    }

    private IQueryable<OAuthBindIdentity> GetGithubBindings(string nodeId)
    {
        return appDbContext.OAuthBindIdentities
            .Where(binding => binding.ProviderKind == OAuthProviderKind.Github && binding.ProviderId == nodeId);
    }

    private async Task<OAuthResult> CompleteGithubSignInAsync(OAuthBindIdentity binding, DeviceInfo deviceInfo)
    {
        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(binding.UserId).ConfigureAwait(false);
        if (!await appDbContext.OAuthBindIdentities.AnyAsync(current => current.Id == binding.Id).ConfigureAwait(false))
        {
            return OAuthResult.Fail("GitHub 绑定已解除，请使用通行证登录 | The GitHub account is no longer linked. Sign in with your Passport.");
        }

        TokenResponse token = await passportService.CreateTokenResponseAsync(binding.UserId, deviceInfo).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return OAuthResult.LoginSuccess(token);
    }

    private async Task<OAuthResult> BindAsync(
        int userId,
        string? credentialVersion,
        GithubUserResponse userResponse,
        GithubAccessTokenResponse accessTokenResponse,
        IQueryable<OAuthBindIdentity> identities)
    {
        using var transaction = appDbContext.Database.IsMySql()
            ? await appDbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted).ConfigureAwait(false)
            : await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(userId).ConfigureAwait(false);
        OAuthResult result = await ApplyBindingAsync(userId, credentialVersion, userResponse, accessTokenResponse, identities).ConfigureAwait(false);
        await transaction.CommitAsync().ConfigureAwait(false);
        return result;
    }

    private async Task<OAuthResult> ApplyBindingAsync(
        int userId,
        string? credentialVersion,
        GithubUserResponse userResponse,
        GithubAccessTokenResponse accessTokenResponse,
        IQueryable<OAuthBindIdentity> identities)
    {
        if (credentialVersion is null ||
            !string.Equals(credentialVersion, await passportService.GetCredentialVersionAsync(userId).ConfigureAwait(false), StringComparison.Ordinal))
        {
            return OAuthResult.Fail("通行证凭证已变更，请重新登录再绑定 GitHub | Passport credentials changed. Sign in again before linking GitHub");
        }

        OAuthBindIdentity? identity = await identities.SingleOrDefaultAsync().ConfigureAwait(false);
        if (identity is not null)
        {
            if (userId != identity.UserId)
            {
                return OAuthResult.Fail(BindingOwnedByAnotherPassport);
            }

            identity.DisplayName = userResponse.Login;
            identity.RefreshToken = accessTokenResponse.RefreshToken ?? string.Empty;
            identity.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(accessTokenResponse.RefreshTokenExpiresIn).ToUnixTimeSeconds();
            await appDbContext.OAuthBindIdentities.UpdateAndSaveAsync(identity).ConfigureAwait(false);
            return OAuthResult.BindSuccess();
        }

        IQueryable<OAuthBindIdentity> passportBindings = appDbContext.OAuthBindIdentities
            .Where(existing => existing.ProviderKind == OAuthProviderKind.Github && existing.UserId == userId);
        if (await passportBindings.AnyAsync().ConfigureAwait(false))
        {
            return OAuthResult.Fail(PassportAlreadyLinked);
        }

        OAuthBindIdentity binding = CreateBinding(userResponse, accessTokenResponse);
        binding.UserId = userId;
        try
        {
            await appDbContext.OAuthBindIdentities.AddAndSaveAsync(binding).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            int? ownerId = await identities.Select(existing => (int?)existing.UserId).SingleOrDefaultAsync().ConfigureAwait(false);
            if (ownerId == userId)
            {
                return OAuthResult.BindSuccess();
            }

            if (ownerId is not null)
            {
                return OAuthResult.Fail(BindingOwnedByAnotherPassport);
            }

            if (await passportBindings.AnyAsync().ConfigureAwait(false))
            {
                return OAuthResult.Fail(PassportAlreadyLinked);
            }

            throw;
        }

        return OAuthResult.BindSuccess();
    }

    private async Task<OAuthResult> RegisterAsync(
        GithubUserResponse user,
        GithubAccessTokenResponse accessToken,
        DeviceInfo deviceInfo,
        IQueryable<OAuthBindIdentity> identities,
        string registrationEmail)
    {
        const string AlreadyRegistered = "该邮箱已有胡桃通行证，请先登录胡桃通行证再绑定 GitHub | Sign in to the existing Snap Hutao Passport to link GitHub";
        string? email = await githubApiService.GetVerifiedPrimaryEmailAsync(accessToken.AccessToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(email) || !new EmailAddressAttribute().IsValid(email) ||
            email.EndsWith("@users.noreply.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return OAuthResult.Fail("请在 GitHub 中设置并验证可接收邮件的主邮箱 | Set and verify a primary email address that can receive mail on GitHub");
        }

        if (!string.Equals(email, registrationEmail, StringComparison.OrdinalIgnoreCase))
        {
            return OAuthResult.Fail("GitHub 主邮箱与胡桃验证的邮箱不一致 | The GitHub primary email must match the email verified by Snap Hutao");
        }

        if (await userManager.FindByNameAsync(email).ConfigureAwait(false) is not null)
        {
            return OAuthResult.Fail(AlreadyRegistered);
        }

        OAuthBindIdentity binding = CreateBinding(user, accessToken);
        try
        {
            if ((await passportService.CreateAccountAsync(email, null, binding).ConfigureAwait(false)).User is null)
            {
                return OAuthResult.Fail("通过 GitHub 注册失败，请重试 | GitHub registration failed. Try again.");
            }
        }
        catch (DbUpdateException)
        {
            if (await identities.AnyAsync().ConfigureAwait(false))
            {
                return OAuthResult.Fail("GitHub 绑定已创建，请重新登录 | The GitHub account is already linked. Start a new sign-in.");
            }

            if (await userManager.FindByNameAsync(email).ConfigureAwait(false) is not null)
            {
                return OAuthResult.Fail(AlreadyRegistered);
            }

            throw;
        }

        return await CompleteGithubSignInAsync(binding, deviceInfo).ConfigureAwait(false);
    }
}
