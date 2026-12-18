// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatBuff
{
    public required string Icon { get; init; }

    public required string Name { get; init; }

    public required string Desc { get; init; }

    public required bool IsEnhanced { get; init; }

    public required uint Id { get; init; }
}
