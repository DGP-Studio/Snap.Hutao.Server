// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.AbyssBackup.Payload;

internal sealed record RoleCombatRoundData
{
    public required List<RoleCombatAvatar> Avatars { get; init; }

    public required List<RoleCombatBuff> ChoiceCards { get; init; }

    public required List<RoleCombatBuff> Buffs { get; init; }

    public required bool IsGetMedal { get; init; }

    public required uint RoundId { get; init; }

    [JsonNumberHandling(JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString)]
    public required long FinishTime { get; init; }

    public required GameDate FinishDateTime { get; init; }

    public required List<RoleCombatEnemy> Enemies { get; init; }

    public required RoleCombatSplendourBuffWrapper SplendourBuff { get; init; }

    public bool? IsTarot { get; init; }

    public int? TarotSerialNo { get; init; }
}
