// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_hard_best_avatars")]
[PrimaryKey(nameof(BattleId), nameof(Ordinal))]
internal sealed class HardBestAvatar
{
    public long BattleId { get; set; }

    public int Ordinal { get; set; }

    public uint AvatarId { get; set; }

    public string SideIcon { get; set; } = default!;

    public int DamageValue { get; set; }

    public int DamageType { get; set; }
}
