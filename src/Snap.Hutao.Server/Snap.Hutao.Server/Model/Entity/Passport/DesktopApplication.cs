// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.DesktopAuth;

namespace Snap.Hutao.Server.Model.Entity.Passport;

[Table("desktop_applications")]
public sealed class DesktopApplication
{
    public Guid Id { get; set; }

    [MaxLength(100)]
    public string Name { get; set; } = default!;

    [MaxLength(100)]
    public string Publisher { get; set; } = default!;

    [MaxLength(512)]
    public string ProjectUrl { get; set; } = default!;

    [MaxLength(200)]
    public string RedirectUri { get; set; } = default!;

    [MaxLength(43)]
    public string SubjectKey { get; set; } = default!;

    public DesktopScope Scopes { get; set; }

    public Guid OwnerRevision { get; set; } = Guid.NewGuid();

    public DateTime CreatedAt { get; set; }

    public DateTime? DisabledAt { get; set; }
}
