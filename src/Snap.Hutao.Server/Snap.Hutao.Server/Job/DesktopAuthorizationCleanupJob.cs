// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Quartz;
using Snap.Hutao.Server.Model.Context;

namespace Snap.Hutao.Server.Job;

[DisallowConcurrentExecution]
public sealed class DesktopAuthorizationCleanupJob : IJob
{
    private readonly AppDbContext database;

    public DesktopAuthorizationCleanupJob(AppDbContext database)
    {
        this.database = database;
    }

    public async ValueTask Execute(IJobExecutionContext context, CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        await database.DesktopTokens.Where(token => !token.IsRefresh && token.ExpiresAt <= now)
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);

        await database.DesktopGrants.Where(grant => grant.ExpiresAt <= now || grant.RevokedAt != null
            || (grant.CodeHash != null && grant.CodeExpiresAt <= now))
            .ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
    }
}
