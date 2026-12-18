// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssEntries
{
    public required List<AbyssEntry> Archives { get; init; }

    public required int RemainingSlots { get; init; }

    public Guid? CreateRevision { get; init; }
}
