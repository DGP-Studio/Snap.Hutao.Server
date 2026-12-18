// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_round_buffs")]
[PrimaryKey(nameof(BattleId), nameof(IsChoice), nameof(Ordinal))]
internal sealed class TheaterRoundBuff
{
    public long BattleId { get; set; }

    public bool IsChoice { get; set; }

    public int Ordinal { get; set; }

    public long CardId { get; set; }

    public bool IsEnhanced { get; set; }

    public TheaterCard Card { get; set; } = default!;
}
