// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.GachaLog.WebExport;

public sealed class UigfExportInfo
{
    [JsonPropertyName("export_timestamp")]
    public required long ExportTimestamp { get; init; }

    [JsonPropertyName("export_app")]
    public string ExportApp { get; init; } = "Snap Hutao Server";

    [JsonPropertyName("export_app_version")]
    public required string ExportAppVersion { get; init; }

    [JsonPropertyName("version")]
    public string Version { get; init; } = "v4.1";
}
