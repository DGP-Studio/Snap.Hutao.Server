// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_spiral_summaries")]
[PrimaryKey(nameof(RecordId))]
internal sealed class SpiralSummary
{
    public long RecordId { get; set; }

    public int TotalBattleTimes { get; set; }

    public int TotalWinTimes { get; set; }

    public string MaxFloor { get; set; } = default!;

    public int TotalStar { get; set; }

    public bool IsUnlock { get; set; }

    public bool? IsJustSkippedFloor { get; set; }

    public string? SkippedFloor { get; set; }

    public List<SpiralRank> Rankings { get; set; } = [];

    public List<SpiralFloor> Floors { get; set; } = [];
}
