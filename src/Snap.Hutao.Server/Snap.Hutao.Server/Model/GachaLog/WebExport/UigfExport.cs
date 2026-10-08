// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.GachaLog.WebExport;

public sealed class UigfExport
{
    [JsonPropertyName("info")]
    public required UigfExportInfo Info { get; init; }

    [JsonPropertyName("hk4e")]
    public required List<UigfExportEntry> Entries { get; init; }
}
