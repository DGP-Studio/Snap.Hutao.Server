// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeSchedule
{
    public required uint ScheduleId { get; init; }

    public required long StartTime { get; init; }

    public required long EndTime { get; init; }

    public required GameDate StartDateTime { get; init; }

    public required GameDate EndDateTime { get; init; }

    public required bool IsValid { get; init; }

    public required string Name { get; init; }
}
