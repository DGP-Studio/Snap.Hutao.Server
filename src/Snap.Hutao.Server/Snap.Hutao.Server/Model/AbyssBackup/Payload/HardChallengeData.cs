// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeData
{
    public required HardChallengeSchedule Schedule { get; init; }

    public required HardChallengeDataEntry Single { get; init; }

    public required HardChallengeDataEntry Mp { get; init; }

    public required List<HardChallengeBlingAvatar> Blings { get; init; }
}
