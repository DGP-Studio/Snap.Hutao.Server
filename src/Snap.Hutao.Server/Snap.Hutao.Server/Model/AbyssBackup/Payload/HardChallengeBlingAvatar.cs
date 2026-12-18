// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeBlingAvatar
{
    public required bool IsPlus { get; init; }

    [JsonPropertyName("SideIcon")]
    public string? SideIcon { get; init; }

    public required uint AvatarId { get; init; }

    public required string Name { get; init; }

    public required string Element { get; init; }

    public required string Image { get; init; }

    public required int Rarity { get; init; }
}
