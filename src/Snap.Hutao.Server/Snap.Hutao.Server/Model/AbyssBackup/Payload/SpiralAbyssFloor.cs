// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record SpiralAbyssFloor
{
    public required uint Index { get; init; }

    public required string Icon { get; init; }

    public required bool IsUnlock { get; init; }

    public required long SettleTime { get; init; }

    public required int Star { get; init; }

    public required int MaxStar { get; init; }

    public required List<SpiralAbyssLevel> Levels { get; init; }

    public GameDate? SettleDateTime { get; init; }

    public List<string>? LeyLineDisorder { get; init; }
}
