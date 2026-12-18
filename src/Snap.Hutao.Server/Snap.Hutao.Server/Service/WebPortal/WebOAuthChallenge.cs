// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebOAuthChallenge
{
    public string Verifier { get; init; } = string.Empty;

    public required string Destination { get; init; }

    public WebOAuthPasswordLink? PasswordLink { get; init; }

    public string? EmailScopeNodeId { get; init; }

    public string? BindingSession { get; init; }
}
