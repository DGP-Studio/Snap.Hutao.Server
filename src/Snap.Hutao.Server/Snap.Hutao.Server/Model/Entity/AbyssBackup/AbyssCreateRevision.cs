// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

// Survives deletion of the last archive without retaining its UID or any combat data.
[Table("abyss_create_revisions")]
internal sealed class AbyssCreateRevision
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int UserId { get; set; }

    public Guid Revision { get; set; }
}
