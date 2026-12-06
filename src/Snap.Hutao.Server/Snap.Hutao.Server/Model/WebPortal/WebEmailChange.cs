// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebEmailChange
{
    [Required]
    [EmailAddress]
    [StringLength(254)]
    public string Email { get; init; } = default!;

    [Required]
    public WebEmailCode CurrentEmail { get; init; } = default!;

    [Required]
    public WebEmailCode NewEmail { get; init; } = default!;
}
