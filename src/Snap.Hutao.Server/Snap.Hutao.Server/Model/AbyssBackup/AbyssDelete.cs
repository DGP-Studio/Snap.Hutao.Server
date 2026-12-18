// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssDelete
{
    public required string Uid { get; init; }

    public required AbyssDeleteScope Scope { get; init; }

    public AbyssKind? Kind { get; init; }

    public uint? ScheduleId { get; init; }

    public required Guid ExpectedRevision { get; init; }
}
