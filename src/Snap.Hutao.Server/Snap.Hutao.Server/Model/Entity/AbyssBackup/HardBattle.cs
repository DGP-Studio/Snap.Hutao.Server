// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_hard_challenges")]
[PrimaryKey(nameof(BattleId))]
internal sealed class HardBattle
{
    public long BattleId { get; set; }

    public long ModeId { get; set; }

    public int Ordinal { get; set; }

    public string Name { get; set; } = default!;

    public AbyssBattle Battle { get; set; } = default!;

    public HardMonster Monster { get; set; } = default!;

    public List<HardBestAvatar> BestAvatars { get; set; } = [];
}
