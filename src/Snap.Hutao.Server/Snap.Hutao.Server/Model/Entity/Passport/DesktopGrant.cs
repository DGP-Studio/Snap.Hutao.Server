// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.DesktopAuth;

namespace Snap.Hutao.Server.Model.Entity.Passport;

[Table("desktop_grants")]
[Index(nameof(CodeHash), IsUnique = true)]
[Index(nameof(UserId), nameof(ApplicationId))]
[Index(nameof(ExpiresAt))]
public sealed class DesktopGrant
{
    public Guid Id { get; set; }

    public Guid ApplicationId { get; set; }

    public DesktopApplication Application { get; set; } = default!;

    public int UserId { get; set; }

    public HutaoUser User { get; set; } = default!;

    [MaxLength(256)]
    public string SecurityStamp { get; set; } = default!;

    public DesktopScope Scopes { get; set; }

    [MaxLength(208)]
    public string RedirectUri { get; set; } = default!;

    [MaxLength(43)]
    public string Challenge { get; set; } = default!;

    [MaxLength(64)]
    public string? CodeHash { get; set; }

    public DateTime CodeExpiresAt { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime ExpiresAt { get; set; }

    public DateTime? RevokedAt { get; set; }
}
