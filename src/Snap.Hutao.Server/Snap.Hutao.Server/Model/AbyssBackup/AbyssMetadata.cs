// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public record AbyssMetadata : AbyssKey
{
    public required Guid Revision { get; init; }

    public required string ContentHash { get; init; }

    public required DateTime UpdatedAt { get; init; }
}
