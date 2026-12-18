// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatSplendourBuffLevelEffect
{
    public required string Icon { get; init; }

    public required string Name { get; init; }

    public required string Desc { get; init; }

    public Dictionary<uint, RoleCombatSplendourBuffLink>? Links { get; init; }
}
