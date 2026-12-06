// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class EmailRecoveryRevision
{
    [Required]
    public Guid? Revision { get; set; }
}
