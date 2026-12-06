// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebPasswordChange
{
    [Required]
    [StringLength(1024, MinimumLength = 8)]
    public string Password { get; init; } = default!;

    [StringLength(1024)]
    public string? CurrentPassword { get; init; }

    [EmailAddress]
    [StringLength(254)]
    public string? Email { get; init; }

    public WebEmailCode? Verification { get; init; }
}
