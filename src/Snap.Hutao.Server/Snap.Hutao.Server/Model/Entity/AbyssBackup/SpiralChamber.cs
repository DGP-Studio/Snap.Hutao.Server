// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_spiral_chambers")]
internal sealed class SpiralChamber
{
    public long Id { get; set; }

    public long FloorId { get; set; }

    public int Ordinal { get; set; }

    public uint Index { get; set; }

    public int Star { get; set; }

    public int MaxStar { get; set; }

    public bool HasTopEnemies { get; set; }

    public bool HasBottomEnemies { get; set; }

    public List<SpiralEnemy> Enemies { get; set; } = [];

    public List<SpiralBattle> Battles { get; set; } = [];
}
