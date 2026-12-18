// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_splendours")]
internal sealed class TheaterSplendour
{
    public long Id { get; set; }

    public long BattleId { get; set; }

    public int Ordinal { get; set; }

    public string Name { get; set; } = default!;

    public string Icon { get; set; } = default!;

    public int Level { get; set; }

    public List<TheaterSplendourEffect> Effects { get; set; } = [];
}
