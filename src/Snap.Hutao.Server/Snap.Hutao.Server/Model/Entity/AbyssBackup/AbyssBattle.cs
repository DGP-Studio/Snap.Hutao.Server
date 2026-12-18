// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_battles")]
[Index(nameof(RecordId), nameof(Ordinal), IsUnique = true)]
internal sealed class AbyssBattle
{
    public long Id { get; set; }

    public long RecordId { get; set; }

    public int Ordinal { get; set; }

    public long? FinishedAt { get; set; }

    public int? DurationSeconds { get; set; }

    public List<BattleAvatar> Avatars { get; set; } = [];
}
