// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public record AbyssKey
{
    public required AbyssKind Kind { get; init; }

    public required uint ScheduleId { get; init; }
}
