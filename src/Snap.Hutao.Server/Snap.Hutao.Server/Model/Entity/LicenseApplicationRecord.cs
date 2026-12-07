// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Entity.Passport;

namespace Snap.Hutao.Server.Model.Entity;

[Table("license_application_records")]
[Index(nameof(Status), nameof(PrimaryId))]
public sealed class LicenseApplicationRecord
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long PrimaryId { get; set; }

    public int UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public HutaoUser User { get; set; } = default!;

    public string ProjectUrl { get; set; } = default!;

    [MaxLength(100)]
    public string? ApplicantName { get; set; }

    [MaxLength(100)]
    public string? GithubUsername { get; set; }

    [MaxLength(32)]
    public string? ProjectRole { get; set; }

    public bool OpenSourceLicense { get; set; }

    public bool NoGameCheating { get; set; }

    public bool ResourceCopyright { get; set; }

    public ReviewStatus Status { get; set; }

    public DateTime? SubmittedAt { get; set; }

    public DateTime? ReviewedAt { get; set; }

    public int? ReviewerId { get; set; }

    [MaxLength(500)]
    public string? RejectionReason { get; set; }
}
