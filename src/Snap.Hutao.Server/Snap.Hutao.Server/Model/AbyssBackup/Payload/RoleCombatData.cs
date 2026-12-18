// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatData
{
    public required RoleCombatDetail Detail { get; init; }

    public required RoleCombatStat Stat { get; init; }

    public required RoleCombatSchedule Schedule { get; init; }

    public required bool HasData { get; init; }

    public required bool HasDetailData { get; init; }
}
