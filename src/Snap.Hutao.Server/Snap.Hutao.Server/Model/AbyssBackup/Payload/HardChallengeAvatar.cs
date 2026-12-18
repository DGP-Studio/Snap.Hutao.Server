// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeAvatar
{
    public required uint Level { get; init; }

    public required int Rank { get; init; }

    public required uint AvatarId { get; init; }

    public required string Name { get; init; }

    public required string Element { get; init; }

    public required string Image { get; init; }

    public required int Rarity { get; init; }
}
