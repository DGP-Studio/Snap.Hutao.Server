// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.ClientUserAgent;

public sealed record ClientUserAgentRule
{
    public Guid Id { get; init; }

    public string ClientName { get; init; } = string.Empty;

    public ClientVersionMode Mode { get; init; }

    public string? MinimumVersion { get; init; }

    public string? MaximumVersion { get; init; }

    public bool IncludeMinimum { get; init; } = true;

    public bool IncludeMaximum { get; init; } = true;
}
