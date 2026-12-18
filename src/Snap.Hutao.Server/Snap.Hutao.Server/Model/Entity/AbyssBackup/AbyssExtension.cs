// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.AbyssBackup;

[Table("abyss_extensions")]
internal sealed class AbyssExtension
{
    public long Id { get; set; }

    public long RecordId { get; set; }

    public string Path { get; set; } = default!;

    // Preserve numeric tokens in unknown fields. MySQL JSON may round large identifiers.
    [Column(TypeName = "text")]
    public string Value { get; set; } = default!;
}
