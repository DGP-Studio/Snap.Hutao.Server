// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeMonster
{
    public required string Name { get; init; }

    public required uint Level { get; init; }

    public required string Icon { get; init; }

    public required List<string> Desc { get; init; }

    public required List<HardChallengeMonsterTag> Tags { get; init; }

    public required uint MonsterId { get; init; }
}
