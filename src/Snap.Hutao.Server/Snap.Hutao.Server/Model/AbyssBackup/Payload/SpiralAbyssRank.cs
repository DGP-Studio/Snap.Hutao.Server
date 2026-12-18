// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record SpiralAbyssRank
{
    public required uint AvatarId { get; init; }

    public required string AvatarIcon { get; init; }

    public required int Value { get; init; }

    public required int Rarity { get; init; }
}
