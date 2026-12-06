// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebLicenseRequest
{
    [Required]
    [StringLength(2048)]
    public string ProjectUrl { get; init; } = string.Empty;
}
