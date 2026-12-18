// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_splendour_effects")]
[PrimaryKey(nameof(SplendourId), nameof(Ordinal))]
internal sealed class TheaterSplendourEffect
{
    public long SplendourId { get; set; }

    public int Ordinal { get; set; }

    public long EffectId { get; set; }

    public TheaterEffect Effect { get; set; } = default!;
}
