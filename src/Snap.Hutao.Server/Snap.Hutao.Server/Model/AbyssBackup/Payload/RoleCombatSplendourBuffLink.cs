// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatSplendourBuffLink
{
    public required uint Id { get; init; }

    public required string Name { get; init; }

    public required string Desc { get; init; }
}
