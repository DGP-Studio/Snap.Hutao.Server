// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class EmailRecoveryRequest
{
    [Required]
    [EmailAddress]
    [MaxLength(256)]
    public string Address { get; set; } = default!;

    [Required]
    [MaxLength(500)]
    public string Reason { get; set; } = default!;

    // The account name protects against actions on a stale detail view.
    [Required]
    [MaxLength(256)]
    public string CurrentAddress { get; set; } = default!;

    public Guid? Revision { get; set; }
}
