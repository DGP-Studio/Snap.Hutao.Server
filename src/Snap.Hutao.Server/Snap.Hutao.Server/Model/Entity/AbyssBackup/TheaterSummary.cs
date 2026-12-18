// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup.Payload;

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_summaries")]
[PrimaryKey(nameof(RecordId))]
internal sealed class TheaterSummary
{
    public long RecordId { get; set; }

    public int ScheduleType { get; set; }

    public GameDate StartDateTime { get; set; } = default!;

    public GameDate EndDateTime { get; set; } = default!;

    public bool HasData { get; set; }

    public bool HasDetailData { get; set; }

    public string? LineupLink { get; set; }

    public int TotalUseTime { get; set; }

    public bool IsShowBattleStats { get; set; }

    public List<TheaterStat> Stats { get; set; } = [];

    public List<TheaterReserve> Reserves { get; set; } = [];

    public List<TheaterAvatarStat> AvatarStats { get; set; } = [];

    public List<TheaterRound> Rounds { get; set; } = [];

    public List<TheaterCard> Cards { get; set; } = [];

    public List<TheaterEffect> Effects { get; set; } = [];
}
