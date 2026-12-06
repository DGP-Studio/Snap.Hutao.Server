// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class DeveloperIdentityUpdate
{
    [Required]
    public bool? Enabled { get; set; }

    [Required]
    [MaxLength(128)]
    public string Revision { get; set; } = default!;

    [Required]
    [MaxLength(500)]
    public string Reason { get; set; } = default!;
}
