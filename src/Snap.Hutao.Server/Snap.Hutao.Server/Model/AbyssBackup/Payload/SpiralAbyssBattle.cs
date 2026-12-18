// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record SpiralAbyssBattle
{
    public required int Index { get; init; }

    public required long Timestamp { get; init; }

    public required List<SpiralAbyssAvatar> Avatars { get; init; }

    public GameDate? SettleDateTime { get; init; }
}
