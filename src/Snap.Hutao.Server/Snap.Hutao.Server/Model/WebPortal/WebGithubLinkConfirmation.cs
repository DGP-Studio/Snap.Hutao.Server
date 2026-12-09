// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebGithubLinkConfirmation
{
    [Required]
    [StringLength(32, MinimumLength = 32)]
    public string RequestId { get; init; } = default!;

    [Required]
    [StringLength(1024)]
    public string Password { get; init; } = default!;

    [StringLength(2048)]
    public string? TurnstileToken { get; init; }
}
