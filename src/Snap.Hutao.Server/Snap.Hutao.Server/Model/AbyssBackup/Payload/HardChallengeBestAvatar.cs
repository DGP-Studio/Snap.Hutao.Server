// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeBestAvatar
{
    public required uint AvatarId { get; init; }

    public required string SideIcon { get; init; }

    public required int Dps { get; init; }

    public required int Type { get; init; }
}
