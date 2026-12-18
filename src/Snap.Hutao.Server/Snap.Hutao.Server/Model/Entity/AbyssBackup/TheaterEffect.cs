// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_theater_effect_definitions")]
internal sealed class TheaterEffect
{
    public long Id { get; set; }

    public long RecordId { get; set; }

    public string Icon { get; set; } = default!;

    public string Name { get; set; } = default!;

    public string Description { get; set; } = default!;

    public bool HasLinks { get; set; }

    public List<TheaterLink> Links { get; set; } = [];
}
