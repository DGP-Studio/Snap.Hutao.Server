// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatSchedule
{
    public required long StartTime { get; init; }

    public required long EndTime { get; init; }

    public required int ScheduleType { get; init; }

    public required uint ScheduleId { get; init; }

    public required GameDate StartDateTime { get; init; }

    public required GameDate EndDateTime { get; init; }
}
