// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_effect_links")]
[PrimaryKey(nameof(EffectId), nameof(LinkKey))]
internal sealed class TheaterLink
{
    public long EffectId { get; set; }

    public uint LinkKey { get; set; }

    public uint LinkId { get; set; }

    public string Name { get; set; } = default!;

    public string Description { get; set; } = default!;
}
