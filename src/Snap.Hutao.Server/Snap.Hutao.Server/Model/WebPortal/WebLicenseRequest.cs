// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebLicenseRequest
{
    [Required]
    [StringLength(100)]
    public string ApplicantName { get; init; } = string.Empty;

    [Required]
    [StringLength(100)]
    [RegularExpression("[a-zA-Z0-9-]+")]
    public string GithubUsername { get; init; } = string.Empty;

    [Required]
    [StringLength(2048)]
    public string ProjectUrl { get; init; } = string.Empty;

    [Required]
    [RegularExpression("author|coreDeveloper|itLead|other")]
    public string ProjectRole { get; init; } = string.Empty;

    public bool OpenSourceLicense { get; init; }

    public bool NoGameCheating { get; init; }

    public bool ResourceCopyright { get; init; }
}
