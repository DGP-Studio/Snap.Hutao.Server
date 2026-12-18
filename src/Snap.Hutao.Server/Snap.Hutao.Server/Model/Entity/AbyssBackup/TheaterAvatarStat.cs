// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_avatar_stats")]
[PrimaryKey(nameof(RecordId), nameof(Kind), nameof(Ordinal))]
internal sealed class TheaterAvatarStat
{
    public long RecordId { get; set; }

    public TheaterMetric Kind { get; set; }

    public int Ordinal { get; set; }

    public uint AvatarId { get; set; }

    public string AvatarIcon { get; set; } = default!;

    public string Value { get; set; } = default!;

    public long? NumericValue { get; set; }

    public int Rarity { get; set; }
}
