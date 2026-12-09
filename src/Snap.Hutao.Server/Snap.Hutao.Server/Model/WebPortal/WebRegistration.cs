// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public class WebRegistration
{
    [Required]
    [EmailAddress]
    [StringLength(254)]
    public string Email { get; init; } = default!;

    [Required]
    public WebEmailCode Verification { get; init; } = default!;
}
