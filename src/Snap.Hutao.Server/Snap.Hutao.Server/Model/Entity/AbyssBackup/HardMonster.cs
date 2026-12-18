// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_hard_monsters")]
[PrimaryKey(nameof(BattleId))]
[Index(nameof(MonsterId), nameof(BattleId))]
internal sealed class HardMonster
{
    public long BattleId { get; set; }

    public uint MonsterId { get; set; }

    public string Name { get; set; } = default!;

    public uint Level { get; set; }

    public string Icon { get; set; } = default!;

    public List<HardMonsterDescription> Descriptions { get; set; } = [];

    public List<HardMonsterTag> Tags { get; set; } = [];
}
