// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Metadata;

namespace Snap.Hutao.Server.Model.GachaLog;

internal sealed class GachaBackupItem
{
    public string Uid { get; init; } = default!;

    public long Id { get; init; }

    public GachaConfigType GachaType { get; init; }

    public GachaConfigType QueryType { get; init; }

    public int ItemId { get; init; }

    public DateTimeOffset Time { get; init; }
}
