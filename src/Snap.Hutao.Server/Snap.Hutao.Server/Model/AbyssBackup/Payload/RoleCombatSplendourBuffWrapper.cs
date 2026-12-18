// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatSplendourBuffWrapper
{
    public required RoleCombatSplendourBuffSummary Summary { get; init; }

    public required List<RoleCombatSplendourBuff> Buffs { get; init; }
}
