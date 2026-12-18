// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.OAuth;

namespace Snap.Hutao.Server.Service.WebPortal;

internal sealed class WebOAuthAccounts(AppDbContext appDbContext, PassportService passportService, UserManager<HutaoUser> userManager, AppOptions options)
{
    internal async Task<(bool Found, HutaoUser? User)> FindOwnerAsync(OAuthProviderKind kind, string providerId, string username)
    {
        var bindings = appDbContext.OAuthBindIdentities.Where(binding => binding.ProviderKind == kind && binding.ProviderId == providerId);
        var owner = await bindings.Select(binding => new { binding.Id, binding.UserId }).SingleOrDefaultAsync().ConfigureAwait(false);
        if (owner is null)
        {
            return (false, null);
        }

        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(owner.UserId).ConfigureAwait(false);
        var current = await bindings.Include(binding => binding.User)
            .SingleOrDefaultAsync(binding => binding.Id == owner.Id && binding.UserId == owner.UserId).ConfigureAwait(false);
        if (current is not null && kind == OAuthProviderKind.Discord && current.DisplayName != username)
        {
            current.DisplayName = username;
            await appDbContext.SaveChangesAsync().ConfigureAwait(false);
        }

        await transaction.CommitAsync().ConfigureAwait(false);
        return (true, current?.User);
    }

    internal async Task<(HutaoUser? User, WebOAuthPasswordLink? Link, string? Error)> RegisterOrLinkAsync(OAuthBindIdentity identity, string email)
    {
        if (await userManager.FindByNameAsync(email).ConfigureAwait(false) is { } existing)
        {
            if (existing.PasswordHash is null || await appDbContext.OAuthBindIdentities.AnyAsync(binding =>
                binding.UserId == existing.Id && binding.ProviderKind == identity.ProviderKind).ConfigureAwait(false))
            {
                return (null, null, "signInToLink");
            }

            identity.UserId = existing.Id;
            return (null, new()
            {
                Email = existing.UserName!,
                CredentialVersion = PassportService.HashCredentialStamp(existing.SecurityStamp ?? string.Empty),
                Identity = identity,
                RequestId = Guid.NewGuid().ToString("N"),
            }, null);
        }

        using var creation = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);

        // Lock only the settings row. Other account lookups need no range locks.
        if (!await RegistrationEnabledAsync(identity.ProviderKind).ConfigureAwait(false))
        {
            return (null, null, "registrationClosed");
        }

        try
        {
            var created = await passportService.InsertAccountAsync(email, null, identity).ConfigureAwait(false);
            if (created.User is not null)
            {
                await creation.CommitAsync().ConfigureAwait(false);
            }

            return (created.User, null, created.User is null ? "failed" : null);
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlConnector.MySqlException { Number: 1062 })
        {
            // A concurrent registration must never implicitly link or sign in to its winner.
            return (null, null, "failed");
        }
    }

    internal async Task<HutaoUser?> CompletePasswordLinkAsync(WebOAuthPasswordLink link)
    {
        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        HutaoUser? user = await passportService.LoadAccountForUpdateAsync(link.Identity.UserId).ConfigureAwait(false);
        if (user is null || user.UserName != link.Email || PassportService.HashCredentialStamp(user.SecurityStamp ?? string.Empty) != link.CredentialVersion
            || await appDbContext.OAuthBindIdentities.AnyAsync(binding => binding.ProviderKind == link.Identity.ProviderKind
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

    internal async Task<string> BindDiscordAsync(HutaoUser user, OAuthBindIdentity identity)
    {
        string version = PassportService.HashCredentialStamp(user.SecurityStamp ?? string.Empty);
        using var transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
        await appDbContext.LockAccountAsync(user.Id).ConfigureAwait(false);
        if (version != await passportService.GetCredentialVersionAsync(user.Id).ConfigureAwait(false))
        {
            return "expired";
        }

        var existing = await appDbContext.OAuthBindIdentities.Where(binding => binding.ProviderKind == OAuthProviderKind.Discord
            && (binding.UserId == user.Id || binding.ProviderId == identity.ProviderId)).ToListAsync().ConfigureAwait(false);
        if (existing.Any(binding => binding.UserId != user.Id || binding.ProviderId != identity.ProviderId))
        {
            return "conflict";
        }

        if (existing.Count == 0)
        {
            identity.UserId = user.Id;
            appDbContext.OAuthBindIdentities.Add(identity);
        }
        else
        {
            existing.Single().DisplayName = identity.DisplayName;
        }

        try
        {
            await appDbContext.SaveChangesAsync().ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);
            return "linked";
        }
        catch (DbUpdateException exception) when (exception.InnerException is MySqlConnector.MySqlException { Number: 1062 })
        {
            return "conflict";
        }
    }

    private async Task<bool> RegistrationEnabledAsync(OAuthProviderKind kind)
    {
        if (kind == OAuthProviderKind.Discord)
        {
            var discord = appDbContext.Database.IsMySql()
                ? (await appDbContext.WebDiscordSettings.FromSqlRaw("SELECT * FROM web_discord_settings WHERE Id = 1 FOR SHARE")
                    .AsNoTracking().ToListAsync().ConfigureAwait(false)).Single()
                : await appDbContext.WebDiscordSettings.AsNoTracking().SingleAsync(row => row.Id == 1).ConfigureAwait(false);
            return discord.Enabled ?? options.DiscordOAuth.RegistrationEnabled;
        }

        var github = appDbContext.Database.IsMySql()
            ? (await appDbContext.WebGithubSettings.FromSqlRaw("SELECT * FROM web_github_settings WHERE Id = 1 FOR SHARE")
                .AsNoTracking().ToListAsync().ConfigureAwait(false)).Single()
            : await appDbContext.WebGithubSettings.AsNoTracking().SingleAsync(row => row.Id == 1).ConfigureAwait(false);
        return github.Enabled ?? options.Github.RegistrationEnabled;
    }
}
