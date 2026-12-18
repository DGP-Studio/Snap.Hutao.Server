// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record SpiralAbyssAvatar
{
    public required uint Id { get; init; }

    public required string Icon { get; init; }

    public required int Level { get; init; }

    public required int Rarity { get; init; }
}
