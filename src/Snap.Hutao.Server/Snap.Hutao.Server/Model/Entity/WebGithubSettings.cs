// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity;

[Table("web_github_settings")]
public sealed class WebGithubSettings
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    [ConcurrencyCheck]
    public Guid Revision { get; set; }

    public bool? Enabled { get; set; }
}
