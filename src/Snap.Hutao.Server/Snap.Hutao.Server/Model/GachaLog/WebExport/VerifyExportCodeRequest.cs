// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.GachaLog.WebExport;

public sealed class VerifyExportCodeRequest
{
    [Required]
    [RegularExpression("^[a-f0-9]{64}$")]
    public string RequestId { get; set; } = string.Empty;

    [Required]
    [RegularExpression("^[0-9]{6}$")]
    public string Code { get; set; } = string.Empty;
}
