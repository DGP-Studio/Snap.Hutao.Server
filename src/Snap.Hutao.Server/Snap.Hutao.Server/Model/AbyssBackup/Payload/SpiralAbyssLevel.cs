// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record SpiralAbyssLevel
{
    public required uint Index { get; init; }

    public required int Star { get; init; }

    public required int MaxStar { get; init; }

    public required List<SpiralAbyssBattle> Battles { get; init; }

    public List<SpiralAbyssMonster>? TopHalfFloorMonster { get; init; }

    public List<SpiralAbyssMonster>? BottomHalfFloorMonster { get; init; }
}
