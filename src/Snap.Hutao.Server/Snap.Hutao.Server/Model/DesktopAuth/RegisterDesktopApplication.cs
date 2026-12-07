// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.DesktopAuth;

public sealed class RegisterDesktopApplication
{
    [Required]
    [MaxLength(100)]
    public string Name { get; set; } = default!;

    [Required]
    [MaxLength(100)]
    public string Publisher { get; set; } = default!;

    [Required]
    [MaxLength(512)]
    public string ProjectUrl { get; set; } = default!;

    [Required]
    [MaxLength(206)]
    public string RedirectUri { get; set; } = default!;

    [Required]
    [MaxLength(100)]
    public string Scope { get; set; } = default!;
}
