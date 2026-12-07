// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebGithubChallenge
{
    public required string Verifier { get; init; }

    public required string Destination { get; init; }

    public string? BindingSession { get; init; }
}
