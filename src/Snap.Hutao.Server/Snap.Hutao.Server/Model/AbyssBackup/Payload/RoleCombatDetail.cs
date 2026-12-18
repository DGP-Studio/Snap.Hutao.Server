// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatDetail
{
    public required List<RoleCombatRoundData> RoundsData { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public RoleCombatStat? DetailStat { get; init; }

    public string? LineupLink { get; init; }

    public required List<RoleCombatAvatar> BackupAvatars { get; init; }

    public required RoleCombatFightStatistics FightStatisic { get; init; }
}
