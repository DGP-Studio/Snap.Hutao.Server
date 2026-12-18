// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_spiral_rankings")]
[PrimaryKey(nameof(RecordId), nameof(Kind), nameof(Ordinal))]
internal sealed class SpiralRank
{
    public long RecordId { get; set; }

    public SpiralRankKind Kind { get; set; }

    public int Ordinal { get; set; }

    public uint AvatarId { get; set; }

    public string AvatarIcon { get; set; } = default!;

    public int Value { get; set; }

    public int Rarity { get; set; }
}
