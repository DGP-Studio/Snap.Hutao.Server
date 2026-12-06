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

namespace Snap.Hutao.Server.Service.Github;

// Scoped
public class GithubService : IOAuthProvider
{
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

        IQueryable<OAuthBindIdentity> identities = appDbContext.OAuthBindIdentities
            .Where(binding => binding.ProviderKind == OAuthProviderKind.Github && binding.ProviderId == userResponse.NodeId);
        OAuthBindIdentity? identity = await identities.SingleOrDefaultAsync().ConfigureAwait(false);

        if (state.UserId is -1)
        {
            if (identity is not null)
            {
                TokenResponse token = await passportService.CreateTokenResponseAsync(identity.UserId, state.DeviceInfo).ConfigureAwait(false);
                return OAuthResult.LoginSuccess(token);
            }

            if (state.Register && githubOptions.RegistrationEnabled)
            {
                return await RegisterAsync(userResponse, accessTokenResponse, state.DeviceInfo, identities).ConfigureAwait(false);
            }

            return OAuthResult.Fail("当前 GitHub 账号未绑定胡桃通行证 | The current GitHub account is not bound to Snap Hutao Passport");
        }

        if (identity is not null)
        {
            if (state.UserId != identity.UserId)
            {
                return OAuthResult.Fail("当前 GitHub 账号已绑定其他的胡桃通行证 | The current GitHub account is already bound to another Snap Hutao Passport");
            }

            identity.DisplayName = userResponse.Login;
            identity.RefreshToken = accessTokenResponse.RefreshToken ?? string.Empty;
            identity.ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(accessTokenResponse.RefreshTokenExpiresIn).ToUnixTimeSeconds();
            await appDbContext.OAuthBindIdentities.UpdateAndSaveAsync(identity).ConfigureAwait(false);
            return OAuthResult.BindSuccess();
        }

        OAuthBindIdentity binding = CreateBinding(userResponse, accessTokenResponse);
        binding.UserId = state.UserId;
        try
        {
            await appDbContext.OAuthBindIdentities.AddAndSaveAsync(binding).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            int? ownerId = await identities.Select(existing => (int?)existing.UserId).SingleOrDefaultAsync().ConfigureAwait(false);
            if (ownerId is null)
            {
                throw;
            }

            if (ownerId != state.UserId)
            {
                return OAuthResult.Fail("当前 GitHub 账号已绑定其他的胡桃通行证 | The current GitHub account is already bound to another Snap Hutao Passport");
            }
        }

        return OAuthResult.BindSuccess();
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

    private async Task<OAuthResult> RegisterAsync(
        GithubUserResponse user,
        GithubAccessTokenResponse accessToken,
        DeviceInfo deviceInfo,
        IQueryable<OAuthBindIdentity> identities)
    {
        const string AlreadyRegistered = "该邮箱已有胡桃通行证，请先登录胡桃通行证再绑定 GitHub | Sign in to the existing Snap Hutao Passport to link GitHub";
        string? email = await githubApiService.GetVerifiedPrimaryEmailAsync(accessToken.AccessToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(email) || !new EmailAddressAttribute().IsValid(email) ||
            email.EndsWith("@users.noreply.github.com", StringComparison.OrdinalIgnoreCase))
        {
            return OAuthResult.Fail("请在 GitHub 中设置并验证可接收邮件的主邮箱 | Set and verify a primary email address that can receive mail on GitHub");
        }

        if (await userManager.FindByNameAsync(email).ConfigureAwait(false) is not null)
        {
            return OAuthResult.Fail(AlreadyRegistered);
        }

        OAuthBindIdentity binding = CreateBinding(user, accessToken);
        try
        {
            if (!await passportService.RegisterGithubAsync(email, binding).ConfigureAwait(false))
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

        TokenResponse token = await passportService.CreateTokenResponseAsync(binding.UserId, deviceInfo).ConfigureAwait(false);
        return OAuthResult.LoginSuccess(token);
    }
}