// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Extension;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;

namespace Snap.Hutao.Server.Service.Expire;

// Singleton
public sealed class GachaLogExpireService : IExpireService
{
    private readonly IServiceProvider serviceProvider;

    public GachaLogExpireService(IServiceProvider serviceProvider)
    {
        this.serviceProvider = serviceProvider;
    }

    public async ValueTask<TermExtendResult> ExtendTermForUserNameAsync(string userName, int days)
    {
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            UserManager<HutaoUser> userManager = scope.ServiceProvider.GetRequiredService<UserManager<HutaoUser>>();

            HutaoUser? user = await userManager.FindByNameAsync(userName).ConfigureAwait(false);

            if (user == null)
            {
                return new(TermExtendResultKind.NoSuchUser);
            }

            AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            using var transaction = await db.Database.BeginTransactionAsync().ConfigureAwait(false);
            string? originalName = user.NormalizedUserName;
            if (!await db.ReloadAccountForUpdateAsync(user).ConfigureAwait(false))
            {
                return new(TermExtendResultKind.NoSuchUser);
            }

            if (!string.Equals(originalName, user.NormalizedUserName, StringComparison.Ordinal))
            {
                return new(TermExtendResultKind.DbError);
            }

            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            if (user.GachaLogExpireAt < now)
            {
                user.GachaLogExpireAt = now;
            }

            user.GachaLogExpireAt += (long)TimeSpan.FromDays(days).TotalSeconds;

            IdentityResult result = await userManager.UpdateAsync(user).ConfigureAwait(false);

            if (!result.Succeeded)
            {
                return new(TermExtendResultKind.DbError);
            }

            DateTimeOffset expiresAt = DateTimeOffset.FromUnixTimeSeconds(user.GachaLogExpireAt);
            await transaction.CommitAsync().ConfigureAwait(false);
            return new(TermExtendResultKind.Ok, expiresAt);
        }
    }

    public async ValueTask<TermExtendResult> ExtendTermForUserAsync(DbSet<HutaoUser> users, HutaoUser user, int days)
    {
        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (user.GachaLogExpireAt < now)
        {
            user.GachaLogExpireAt = now;
        }

        user.GachaLogExpireAt += (long)TimeSpan.FromDays(days).TotalSeconds;

        int result = await users.UpdateAndSaveAsync(user).ConfigureAwait(false);

        if (result is 0)
        {
            return new(TermExtendResultKind.DbError);
        }

        return new(TermExtendResultKind.Ok, DateTimeOffset.FromUnixTimeSeconds(user.GachaLogExpireAt));
    }

    public async ValueTask<DateTimeOffset> ExtendTermForAllUsersAsync(int days)
    {
        long nowTick = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        int seconds = days * 24 * 60 * 60;

        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            AppDbContext appDbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            await appDbContext.Users
                .Where(user => user.GachaLogExpireAt < nowTick)
                .ExecuteUpdateAsync(user => user.SetProperty(u => u.GachaLogExpireAt, u => nowTick))
                .ConfigureAwait(false);

            await appDbContext.Users
                .ExecuteUpdateAsync(user => user.SetProperty(u => u.GachaLogExpireAt, u => u.GachaLogExpireAt + seconds))
                .ConfigureAwait(false);
        }

        nowTick += seconds;
        return DateTimeOffset.FromUnixTimeSeconds(nowTick);
    }
}