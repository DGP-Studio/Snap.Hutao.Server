// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record SpiralAbyss
{
    public required uint ScheduleId { get; init; }

    public required long StartTime { get; init; }

    public required long EndTime { get; init; }

    public required int TotalBattleTimes { get; init; }

    public required int TotalWinTimes { get; init; }

    public required string MaxFloor { get; init; }

    public required List<SpiralAbyssRank> RevealRank { get; init; }

    public required List<SpiralAbyssRank> DefeatRank { get; init; }

    public required List<SpiralAbyssRank> DamageRank { get; init; }

    public required List<SpiralAbyssRank> TakeDamageRank { get; init; }

    public required List<SpiralAbyssRank> NormalSkillRank { get; init; }

    public required List<SpiralAbyssRank> EnergySkillRank { get; init; }

    public required List<SpiralAbyssFloor> Floors { get; init; }

    public required int TotalStar { get; init; }

    public required bool IsUnlock { get; init; }

    public bool? IsJustSkippedFloor { get; init; }

    public string? SkippedFloor { get; init; }
}
