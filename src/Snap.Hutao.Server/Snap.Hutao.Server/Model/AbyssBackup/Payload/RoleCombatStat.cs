// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatStat
{
    public required int DifficultyId { get; init; }

    public required uint MaxRoundId { get; init; }

    public required int Heraldry { get; init; }

    public required List<int> GetMedalRoundList { get; init; }

    public required int MedalNum { get; init; }

    public required int CoinNum { get; init; }

    public required int AvatarBonusNum { get; init; }

    public required int RentCnt { get; init; }

    public int? TarotFinishedCnt { get; init; }
}
