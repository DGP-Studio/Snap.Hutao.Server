// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record HardChallengeBest
{
    public required int Difficulty { get; init; }

    public required int Second { get; init; }

    public required string Icon { get; init; }
}
