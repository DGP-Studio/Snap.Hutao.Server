// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity;

[Table("web_discord_settings")]
public sealed class WebDiscordSettings
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    [ConcurrencyCheck]
    public Guid Revision { get; set; }

    public bool? Enabled { get; set; }
}
