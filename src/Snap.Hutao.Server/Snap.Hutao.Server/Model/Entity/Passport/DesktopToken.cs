// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.Passport;

[Table("desktop_tokens")]
[Index(nameof(ExpiresAt))]
public sealed class DesktopToken
{
    [Key]
    [MaxLength(64)]
    public string Hash { get; set; } = default!;

    public Guid GrantId { get; set; }

    public DesktopGrant Grant { get; set; } = default!;

    public bool IsRefresh { get; set; }

    public DateTime ExpiresAt { get; set; }

    public DateTime? ConsumedAt { get; set; }
}
