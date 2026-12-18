// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.AbyssBackup.Payload;

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_hard_summaries")]
[PrimaryKey(nameof(RecordId))]
internal sealed class HardSummary
{
    public long RecordId { get; set; }

    public GameDate StartDateTime { get; set; } = default!;

    public GameDate EndDateTime { get; set; } = default!;

    public bool IsValid { get; set; }

    public string Name { get; set; } = default!;

    public List<HardMode> Modes { get; set; } = [];

    public List<HardBling> Blings { get; set; } = [];
}
