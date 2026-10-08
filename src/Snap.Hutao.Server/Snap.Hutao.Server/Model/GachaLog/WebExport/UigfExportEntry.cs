// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.GachaLog.WebExport;

public sealed class UigfExportEntry
{
    [JsonPropertyName("uid")]
    public required string Uid { get; init; }

    [JsonPropertyName("timezone")]
    public int TimeZone { get; init; }

    [JsonPropertyName("list")]
    public required List<UigfExportItem> Items { get; init; }
}
