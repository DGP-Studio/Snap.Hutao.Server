// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.GachaLog.WebExport;

public sealed class UigfExportItem
{
    [JsonPropertyName("uigf_gacha_type")]
    public required string QueryType { get; init; }

    [JsonPropertyName("gacha_type")]
    public required string GachaType { get; init; }

    [JsonPropertyName("item_id")]
    public required string ItemId { get; init; }

    [JsonPropertyName("time")]
    public required string Time { get; init; }

    [JsonPropertyName("id")]
    public required string Id { get; init; }
}
