// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatFightStatistics
{
    public RoleCombatAvatarStatistics? MaxDefeatAvatar { get; init; }

    public RoleCombatAvatarStatistics? MaxDamageAvatar { get; init; }

    public RoleCombatAvatarStatistics? MaxTakeDamageAvatar { get; init; }

    public RoleCombatAvatarStatistics? TotalCoinConsumed { get; init; }

    public required List<RoleCombatAvatarStatistics> ShortestAvatarList { get; init; }

    public required int TotalUseTime { get; init; }

    public required bool IsShowBattleStats { get; init; }
}
