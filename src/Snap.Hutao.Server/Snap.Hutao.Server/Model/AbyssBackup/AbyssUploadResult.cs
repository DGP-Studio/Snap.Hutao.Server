// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup;

public sealed record AbyssUploadResult : AbyssKey
{
    public required string Status { get; init; }

    public string? Reason { get; init; }

    public Guid? Revision { get; init; }

    public string? ContentHash { get; init; }

    public DateTime? UpdatedAt { get; init; }
}
