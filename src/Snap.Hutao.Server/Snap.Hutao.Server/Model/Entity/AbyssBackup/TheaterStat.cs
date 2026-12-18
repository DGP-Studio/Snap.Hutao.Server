// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_stats")]
[Index(nameof(RecordId), nameof(IsDetail), IsUnique = true)]
internal sealed class TheaterStat
{
    public long Id { get; set; }

    public long RecordId { get; set; }

    public bool IsDetail { get; set; }

    public int DifficultyId { get; set; }

    public uint MaxRoundId { get; set; }

    public int Heraldry { get; set; }

    public int MedalNum { get; set; }

    public int CoinNum { get; set; }

    public int AvatarBonusNum { get; set; }

    public int RentCnt { get; set; }

    public int? TarotFinishedCnt { get; set; }

    public List<TheaterMedal> Medals { get; set; } = [];
}
