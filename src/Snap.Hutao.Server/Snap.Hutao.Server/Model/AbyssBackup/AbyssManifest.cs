// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssManifest
{
    public required AbyssEntry Archive { get; init; }

    public required List<AbyssMetadata> Items { get; init; }
}
