// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Snap.Hutao.Server.Model.Context.Configuration;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Achievement;
using Snap.Hutao.Server.Model.Entity.Announcement;
using Snap.Hutao.Server.Model.Entity.GachaLog;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Entity.Redeem;
using Snap.Hutao.Server.Model.Entity.RoleCombat;
using Snap.Hutao.Server.Model.Entity.SpiralAbyss;
using Snap.Hutao.Server.Model.Entity.Telemetry;
using Snap.Hutao.Server.Service.OAuth;

namespace Snap.Hutao.Server.Model.Context;

public sealed class AppDbContext : IdentityDbContext<HutaoUser, IdentityRole<int>, int>
{
    public AppDbContext(DbContextOptions<AppDbContext> options)
        : base(options)
    {
    }

    #region Infrastructure
    public DbSet<RequestStatistics> RequestStatistics { get; set; } = default!;

    public DbSet<AllowedVersion> AllowedVersions { get; set; } = default!;

    public DbSet<ClientUserAgentPolicy> ClientUserAgentPolicies { get; set; } = default!;

    public DbSet<WebGithubSettings> WebGithubSettings { get; set; } = default!;

    public DbSet<WebDiscordSettings> WebDiscordSettings { get; set; } = default!;

    public DbSet<TurnstileSettings> TurnstileConfigurations { get; set; } = default!;

    public DbSet<LicenseApplicationRecord> Licenses { get; set; } = default!;

    public DbSet<EntityAnnouncement> Announcements { get; set; } = default!;

    public DbSet<PassportVerification> PassportVerifications { get; set; } = default!;

    public DbSet<RegistrationRecord> RegistrationRecords { get; set; } = default!;

    public DbSet<RedeemCode> RedeemCodes { get; set; } = default!;

    public DbSet<RedeemCodeUseItem> RedeemCodeUseItems { get; set; } = default!;
    #endregion

    #region Telemetry
    public DbSet<HutaoLog> HutaoLogs { get; set; } = default!;

    public DbSet<HutaoLogSingleItem> HutaoLogSingleItems { get; set; } = default!;
    #endregion

    #region SpiralAbyss
    public DbSet<LegacyStatistics> Statistics { get; set; } = default!;

    public DbSet<Banned> BannedList { get; set; } = default!;

    public DbSet<EntityRecord> Records { get; set; } = default!;

    public DbSet<EntityAvatar> Avatars { get; set; } = default!;

    public DbSet<EntitySpiralAbyss> SpiralAbysses { get; set; } = default!;

    public DbSet<EntityFloor> SpiralAbyssFloors { get; set; } = default!;

    public DbSet<EntityDamageRank> DamageRanks { get; set; } = default!;

    public DbSet<EntityTakeDamageRank> TakeDamageRanks { get; set; } = default!;
    #endregion

    #region GachaLog
    public DbSet<GachaStatistics> GachaStatistics { get; set; } = default!;

    public DbSet<InvalidGachaUid> InvalidGachaUids { get; set; } = default!;

    public DbSet<EntityGachaItem> GachaItems { get; set; } = default!;

    public DbSet<DesktopGachaItem> DesktopGachaItems { get; set; } = default!;
    #endregion

    #region Achievement WIP
    public DbSet<EntityAchievementArchive> AchievementArchives { get; set; } = default!;

    public DbSet<EntityAchievement> Achievements { get; set; } = default!;
    #endregion

    #region RoleCombat
    public DbSet<RoleCombatRecord> RoleCombatRecords { get; set; } = default!;

    public DbSet<RoleCombatAvatar> RoleCombatAvatars { get; set; } = default!;

    public DbSet<RoleCombatStatistics> RoleCombatStatistics { get; set; } = default!;
    #endregion

    #region Passport
    public DbSet<RefreshToken> RefreshTokens { get; set; } = default!;

    public DbSet<OAuthBindIdentity> OAuthBindIdentities { get; set; } = default!;

    public DbSet<AccountEmailRecovery> AccountEmailRecoveries { get; set; } = default!;

    public DbSet<AccountManagementAudit> AccountManagementAudits { get; set; } = default!;

    public DbSet<BenefitGrant> BenefitGrants { get; set; } = default!;

    public DbSet<DesktopApplication> DesktopApplications { get; set; } = default!;

    public DbSet<DesktopApplicationRequest> DesktopApplicationRequests { get; set; } = default!;

    public DbSet<DesktopGrant> DesktopGrants { get; set; } = default!;

    public DbSet<DesktopToken> DesktopTokens { get; set; } = default!;
    #endregion

    internal Task LockAccountAsync(int userId, CancellationToken cancellationToken = default)
    {
        // With a transaction open, serialize state changes for the same account.
        return Users.Where(user => user.Id == userId)
            .ExecuteUpdateAsync(setters => setters.SetProperty(user => user.SecurityStamp, user => user.SecurityStamp), cancellationToken);
    }

    internal async Task<bool> ReloadAccountForUpdateAsync(HutaoUser user)
    {
        await LockAccountAsync(user.Id).ConfigureAwait(false);
        var entry = Entry(user);
        await entry.ReloadAsync().ConfigureAwait(false);
        return entry.State is not EntityState.Detached;
    }

    internal async Task<bool> TryRemoveOAuthBindingAsync(int userId, OAuthProviderKind kind, long? bindingId = null, CancellationToken cancellationToken = default)
    {
        IQueryable<OAuthBindIdentity> bindings = OAuthBindIdentities.Where(binding => binding.UserId == userId && binding.ProviderKind == kind);
        if (bindingId is long id)
        {
            bindings = bindings.Where(binding => binding.Id == id);
        }

        int removed = await bindings.Where(binding => binding.User.PasswordHash != null).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return removed > 0 || !await bindings.AnyAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        AbyssBackupModel.Configure(modelBuilder);
        modelBuilder.ApplyConfiguration(new EntityFloorConfiguration());
        if (Database.IsMySql())
        {
            modelBuilder.Entity<OAuthBindIdentity>().Property(identity => identity.ProviderId).UseCollation("utf8mb4_bin");
        }

        modelBuilder.Entity<ClientUserAgentPolicy>().HasData(new ClientUserAgentPolicy
        {
            Id = ClientUserAgentPolicy.PolicyId,
            Enabled = true,
            RulesJson = ClientUserAgentPolicy.InitialRules,
            EnabledEndpointsJson = ClientUserAgentPolicy.InitialBackupEndpoints,
            Revision = ClientUserAgentPolicy.InitialRevision,
        });

        modelBuilder.Entity<WebGithubSettings>().HasData(new WebGithubSettings { Id = 1, Revision = Guid.Empty });

        modelBuilder.Entity<WebDiscordSettings>().HasData(new WebDiscordSettings { Id = 1, Revision = Guid.Empty });

        modelBuilder.Entity<TurnstileSettings>().HasData(new TurnstileSettings
        {
            Id = TurnstileSettings.SettingsId,
            Revision = Guid.Empty,
        });
    }
}
