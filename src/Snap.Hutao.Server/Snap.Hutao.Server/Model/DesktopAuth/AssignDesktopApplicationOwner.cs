// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.DesktopAuth;

public sealed class AssignDesktopApplicationOwner
{
    [Range(1, int.MaxValue)]
    public int UserId { get; set; }

    [Required]
    [MaxLength(256)]
    public string UserName { get; set; } = default!;

    [Required]
    public Guid? OwnerRevision { get; set; }
}
