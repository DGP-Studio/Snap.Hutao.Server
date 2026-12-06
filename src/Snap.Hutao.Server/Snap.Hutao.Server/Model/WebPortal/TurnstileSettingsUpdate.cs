// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class TurnstileSettingsUpdate
{
    [Required]
    public Guid? Revision { get; init; }

    [Required]
    public bool? Enabled { get; init; }

    [StringLength(256)]
    public string? SiteKey { get; init; }

    [StringLength(256)]
    public string? SecretKey { get; init; }

    [Required]
    [MaxLength(100)]
    public string[] AllowedHostnames { get; init; } = [];
}
