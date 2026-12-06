// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity;

[Table("turnstile_settings")]
public sealed class TurnstileSettings
{
    public const int SettingsId = 1;

    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    [ConcurrencyCheck]
    public Guid Revision { get; set; }

    public bool? Enabled { get; set; }

    [MaxLength(256)]
    public string? SiteKey { get; set; }

    public string? ProtectedSecretKey { get; set; }

    public string? AllowedHostnamesJson { get; set; }
}
