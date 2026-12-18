// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssRetrievedItem : AbyssMetadata
{
    public required JsonElement Payload { get; init; }
}
