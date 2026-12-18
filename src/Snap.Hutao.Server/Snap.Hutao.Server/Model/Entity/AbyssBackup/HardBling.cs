// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_hard_bling_avatars")]
[PrimaryKey(nameof(RecordId), nameof(Ordinal))]
internal sealed class HardBling
{
    public long RecordId { get; set; }

    public int Ordinal { get; set; }

    public uint AvatarId { get; set; }

    public string Name { get; set; } = default!;

    public string Element { get; set; } = default!;

    public string Image { get; set; } = default!;

    public int Rarity { get; set; }

    public bool IsPlus { get; set; }

    public string? SideIcon { get; set; }
}
