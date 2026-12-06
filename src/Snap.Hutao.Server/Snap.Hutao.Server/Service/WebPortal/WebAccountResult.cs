// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Service.WebPortal;

internal sealed record WebAccountResult
{
    public int Status { get; init; } = StatusCodes.Status204NoContent;

    public string? Error { get; init; }

    public string? RequestId { get; init; }

    public int RetryAfter { get; init; }
}
