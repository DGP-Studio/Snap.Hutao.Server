// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_reserves")]
[PrimaryKey(nameof(RecordId), nameof(Ordinal))]
[Index(nameof(AvatarId), nameof(RecordId))]
internal sealed class TheaterReserve
{
    public long RecordId { get; set; }

    public int Ordinal { get; set; }

    public uint AvatarId { get; set; }

    public int AvatarType { get; set; }

    public string Name { get; set; } = default!;

    public string Element { get; set; } = default!;

    public string Image { get; set; } = default!;

    public uint Level { get; set; }

    public int Rarity { get; set; }
}
