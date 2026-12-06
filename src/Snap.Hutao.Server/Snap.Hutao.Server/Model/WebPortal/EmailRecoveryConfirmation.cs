// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class EmailRecoveryConfirmation
{
    [Required]
    [RegularExpression("^[0-9a-fA-F]{64}$")]
    public string Code { get; set; } = default!;
}
