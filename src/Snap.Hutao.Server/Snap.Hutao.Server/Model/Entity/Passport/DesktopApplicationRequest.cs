// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.DesktopAuth;

namespace Snap.Hutao.Server.Model.Entity.Passport;

[Table("desktop_application_requests")]
[Index(nameof(UserId), nameof(SubmissionId), IsUnique = true)]
[Index(nameof(Status), nameof(CreatedAt))]
[Index(nameof(ApplicationId), IsUnique = true)]
public sealed class DesktopApplicationRequest
{
    public Guid Id { get; set; }

    public Guid SubmissionId { get; set; }

    public int UserId { get; set; }

    public HutaoUser User { get; set; } = default!;

    public Guid? TargetClientId { get; set; }

    public Guid? ApplicationId { get; set; }

    public DesktopApplication? Application { get; set; }

    [MaxLength(100)]
    public string Name { get; set; } = default!;

    [MaxLength(100)]
    public string Publisher { get; set; } = default!;

    [MaxLength(512)]
    public string ProjectUrl { get; set; } = default!;

    [MaxLength(200)]
    public string RedirectUri { get; set; } = default!;

    public DesktopScope Scopes { get; set; }

    public ReviewStatus Status { get; set; }

    public DateTime CreatedAt { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public int? ReviewerId { get; set; }

    [MaxLength(500)]
    public string? RejectionReason { get; set; }
}
