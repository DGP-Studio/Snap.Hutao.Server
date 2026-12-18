// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_spiral_enemies")]
[PrimaryKey(nameof(ChamberId), nameof(Half), nameof(Ordinal))]
internal sealed class SpiralEnemy
{
    public long ChamberId { get; set; }

    public byte Half { get; set; }

    public int Ordinal { get; set; }

    public string Name { get; set; } = default!;

    public string Icon { get; set; } = default!;

    public int Level { get; set; }
}
