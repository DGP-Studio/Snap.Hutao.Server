// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup;

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_archives")]
[Index(nameof(UserId), nameof(Uid), IsUnique = true)]
internal sealed class AbyssArchive
{
    public long Id { get; set; }

    public int UserId { get; set; }

    [MaxLength(10)]
    public string Uid { get; set; } = default!;

    public byte Region { get; set; }

    public Guid Revision { get; set; }

    public Guid SpiralRevision { get; set; }

    public Guid TheaterRevision { get; set; }

    public Guid HardRevision { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public Guid GetRevision(AbyssKind kind)
    {
        return kind switch
        {
            AbyssKind.SpiralAbyss => SpiralRevision,
            AbyssKind.RoleCombat => TheaterRevision,
            AbyssKind.HardChallenge => HardRevision,
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };
    }

    public void Touch(IEnumerable<AbyssKind> kinds, DateTime now)
    {
        Revision = Guid.NewGuid();
        UpdatedAt = now;
        foreach (AbyssKind kind in kinds.Distinct())
        {
            switch (kind)
            {
                case AbyssKind.SpiralAbyss:
                    SpiralRevision = Guid.NewGuid();
                    break;
                case AbyssKind.RoleCombat:
                    TheaterRevision = Guid.NewGuid();
                    break;
                case AbyssKind.HardChallenge:
                    HardRevision = Guid.NewGuid();
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(kinds));
            }
        }
    }
}
