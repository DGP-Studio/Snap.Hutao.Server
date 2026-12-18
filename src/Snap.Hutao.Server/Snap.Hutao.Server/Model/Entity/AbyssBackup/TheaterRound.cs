// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup.Payload;

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_rounds")]
[PrimaryKey(nameof(BattleId))]
internal sealed class TheaterRound
{
    public long BattleId { get; set; }

    public long RecordId { get; set; }

    public int Ordinal { get; set; }

    public uint RoundId { get; set; }

    public bool IsGetMedal { get; set; }

    public GameDate FinishDateTime { get; set; } = default!;

    public bool? IsTarot { get; set; }

    public int? TarotSerialNo { get; set; }

    public uint TotalLevel { get; set; }

    public string Description { get; set; } = default!;

    public AbyssBattle Battle { get; set; } = default!;

    public List<TheaterEnemy> Enemies { get; set; } = [];

    public List<TheaterRoundBuff> Buffs { get; set; } = [];

    public List<TheaterSplendour> Splendours { get; set; } = [];
}
