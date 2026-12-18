// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_battle_avatars")]
[PrimaryKey(nameof(BattleId), nameof(Slot))]
[Index(nameof(AvatarId), nameof(BattleId))]
internal sealed class BattleAvatar
{
    public long BattleId { get; set; }

    public int Slot { get; set; }

    public uint AvatarId { get; set; }

    public uint Level { get; set; }

    public int Rarity { get; set; }

    public int? Constellation { get; set; }

    public int? SourceType { get; set; }

    public string? Name { get; set; }

    public string? Element { get; set; }

    public string Icon { get; set; } = default!;
}
