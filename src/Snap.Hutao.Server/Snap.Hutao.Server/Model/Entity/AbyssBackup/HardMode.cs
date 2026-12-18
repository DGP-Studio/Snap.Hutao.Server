// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_hard_modes")]
[Index(nameof(RecordId), nameof(Multiplayer), IsUnique = true)]
internal sealed class HardMode
{
    public long Id { get; set; }

    public long RecordId { get; set; }

    public bool Multiplayer { get; set; }

    public bool HasData { get; set; }

    public int? Difficulty { get; set; }

    public int? BestSeconds { get; set; }

    public string? BestIcon { get; set; }

    public List<HardBattle> Challenges { get; set; } = [];
}
