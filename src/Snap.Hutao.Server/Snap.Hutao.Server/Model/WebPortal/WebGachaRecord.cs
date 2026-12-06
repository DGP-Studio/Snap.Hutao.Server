// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebGachaRecord
{
    public required string Id { get; init; }

    public int ItemId { get; init; }

    public int GachaType { get; init; }

    public int QueryType { get; init; }

    public DateTimeOffset Time { get; init; }
}
