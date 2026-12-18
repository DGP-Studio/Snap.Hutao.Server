// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup.Payload;

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_spiral_floors")]
internal sealed class SpiralFloor
{
    public long Id { get; set; }

    public long RecordId { get; set; }

    public int Ordinal { get; set; }

    public uint Index { get; set; }

    public string Icon { get; set; } = default!;

    public bool IsUnlock { get; set; }

    public long SettleTime { get; set; }

    public int Star { get; set; }

    public int MaxStar { get; set; }

    public GameDate? SettleDateTime { get; set; }

    public bool HasDisorders { get; set; }

    public List<SpiralDisorder> Disorders { get; set; } = [];

    public List<SpiralChamber> Chambers { get; set; } = [];
}
