// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssRetrieve
{
    public required string Uid { get; init; }

    public required List<AbyssKey> Items { get; init; }
}
