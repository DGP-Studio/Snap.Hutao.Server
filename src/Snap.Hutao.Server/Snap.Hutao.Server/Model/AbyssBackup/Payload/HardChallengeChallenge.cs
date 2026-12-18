// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeChallenge
{
    public required string Name { get; init; }

    public required int Second { get; init; }

    public required List<HardChallengeAvatar> Teams { get; init; }

    public required List<HardChallengeBestAvatar> BestAvatar { get; init; }

    public required HardChallengeMonster Monster { get; init; }
}
