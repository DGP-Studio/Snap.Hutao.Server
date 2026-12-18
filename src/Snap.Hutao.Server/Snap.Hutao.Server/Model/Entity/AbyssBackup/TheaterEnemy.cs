// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_enemies")]
[PrimaryKey(nameof(BattleId), nameof(Ordinal))]
internal sealed class TheaterEnemy
{
    public long BattleId { get; set; }

    public int Ordinal { get; set; }

    public string Name { get; set; } = default!;

    public string Icon { get; set; } = default!;

    public uint Level { get; set; }
}
