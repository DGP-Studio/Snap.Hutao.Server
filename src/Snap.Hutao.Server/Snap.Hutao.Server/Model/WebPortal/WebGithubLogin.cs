// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebGithubLogin
{
    [StringLength(12)]
    public string? Locale { get; init; }

    [StringLength(150)]
    public string? ReturnTo { get; init; }

    [StringLength(2048)]
    public string? TurnstileToken { get; init; }
}
