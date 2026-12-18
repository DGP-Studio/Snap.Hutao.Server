// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssUpload
{
    public required string Uid { get; init; }

    public Guid? CreateRevision { get; init; }

    public required List<AbyssUploadItem> Items { get; init; }
}
