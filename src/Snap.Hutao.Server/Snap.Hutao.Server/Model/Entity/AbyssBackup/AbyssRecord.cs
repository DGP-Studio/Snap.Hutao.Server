// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup;

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_records")]
[Index(nameof(ArchiveId), nameof(Kind), nameof(ScheduleId), IsUnique = true)]
[Index(nameof(Kind), nameof(ScheduleId))]
internal sealed class AbyssRecord
{
    public long Id { get; set; }

    public long ArchiveId { get; set; }

    public AbyssKind Kind { get; set; }

    public uint ScheduleId { get; set; }

    public long StartTime { get; set; }

    public long EndTime { get; set; }

    public int SchemaVersion { get; set; }

    [MaxLength(32)]
    public byte[] ContentHash { get; set; } = default!;

    public Guid Revision { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public SpiralSummary? Spiral { get; set; }

    public TheaterSummary? Theater { get; set; }

    public HardSummary? Hard { get; set; }

    public List<AbyssBattle> Battles { get; set; } = [];

    public List<AbyssExtension> Extensions { get; set; } = [];
}
