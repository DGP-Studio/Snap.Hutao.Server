// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.GachaLog.WebExport;

public sealed class DownloadExportRequest
{
    [Required]
    [MinLength(1)]
    [MaxLength(100)]
    public string[] Uids { get; set; } = [];
}
