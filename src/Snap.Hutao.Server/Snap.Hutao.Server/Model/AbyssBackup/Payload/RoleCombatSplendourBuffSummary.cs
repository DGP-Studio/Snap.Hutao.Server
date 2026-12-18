// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatSplendourBuffSummary
{
    public required uint TotalLevel { get; init; }

    public required string Desc { get; init; }
}
