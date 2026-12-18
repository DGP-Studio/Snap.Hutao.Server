// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeDataEntry
{
    public HardChallengeBest? Best { get; init; }

    public required List<HardChallengeChallenge> Challenge { get; init; }

    public required bool HasData { get; init; }
}
