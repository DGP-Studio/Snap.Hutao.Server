// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssUploadItem : AbyssKey
{
    public required JsonElement Payload { get; init; }

    public Guid? ExpectedRevision { get; init; }

    public bool ConfirmOverwrite { get; init; }
}
