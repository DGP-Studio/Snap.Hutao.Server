// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_medals")]
[PrimaryKey(nameof(StatId), nameof(Ordinal))]
internal sealed class TheaterMedal
{
    public long StatId { get; set; }

    public int Ordinal { get; set; }

    public int RoundId { get; set; }
}
