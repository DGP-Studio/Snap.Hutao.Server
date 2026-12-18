// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssEntry
{
    public required string Uid { get; init; }

    public required Guid Revision { get; init; }

    public required DateTime UpdatedAt { get; init; }

    public required List<AbyssKindEntry> Kinds { get; init; }
}
