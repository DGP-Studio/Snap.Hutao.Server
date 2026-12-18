// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_hard_monster_tags")]
[PrimaryKey(nameof(BattleId), nameof(Ordinal))]
internal sealed class HardMonsterTag
{
    public long BattleId { get; set; }

    public int Ordinal { get; set; }

    public int Type { get; set; }

    public string Description { get; set; } = default!;
}
