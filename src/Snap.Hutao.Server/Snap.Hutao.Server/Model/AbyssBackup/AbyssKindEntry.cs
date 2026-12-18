// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssKindEntry
{
    public required AbyssKind Kind { get; init; }

    public required int Count { get; init; }

    public required Guid Revision { get; init; }
}
