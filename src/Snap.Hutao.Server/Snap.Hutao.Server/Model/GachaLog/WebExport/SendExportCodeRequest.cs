// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.GachaLog.WebExport;

public sealed class SendExportCodeRequest
{
    [Required]
    [StringLength(254)]
    public string Email { get; set; } = string.Empty;

    [Required]
    [StringLength(2048)]
    public string TurnstileToken { get; set; } = string.Empty;
}
