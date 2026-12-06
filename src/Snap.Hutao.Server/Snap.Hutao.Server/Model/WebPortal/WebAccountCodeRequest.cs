// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebAccountCodeRequest
{
    [StringLength(20)]
    public string? Purpose { get; init; }

    [EmailAddress]
    [StringLength(254)]
    public string? Email { get; init; }

    [StringLength(2048)]
    public string? TurnstileToken { get; init; }

    [StringLength(16)]
    public string? Locale { get; init; }
}
