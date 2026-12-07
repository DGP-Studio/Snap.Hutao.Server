// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

internal sealed class StoredSession
{
    public string AccessToken { get; init; } = default!;

    public string RefreshToken { get; init; } = default!;

    public DateTimeOffset ExpiresAt { get; init; }
}
