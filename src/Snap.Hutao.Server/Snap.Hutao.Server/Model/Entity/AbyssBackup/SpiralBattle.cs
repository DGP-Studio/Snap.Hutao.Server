// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup.Payload;

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_spiral_battles")]
[PrimaryKey(nameof(BattleId))]
internal sealed class SpiralBattle
{
    public long BattleId { get; set; }

    public long ChamberId { get; set; }

    public int Ordinal { get; set; }

    public int Half { get; set; }

    public GameDate? SettleDateTime { get; set; }

    public AbyssBattle Battle { get; set; } = default!;
}
