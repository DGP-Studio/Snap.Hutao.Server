// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_spiral_disorders")]
[PrimaryKey(nameof(FloorId), nameof(Ordinal))]
internal sealed class SpiralDisorder
{
    public long FloorId { get; set; }

    public int Ordinal { get; set; }

    public string Description { get; set; } = default!;
}
