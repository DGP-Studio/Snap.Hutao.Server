// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class ReviewDecision : IValidatableObject
{
    [Required]
    public bool? Approve { get; init; }

    [StringLength(100)]
    public string? ReviewedScope { get; init; }

    [StringLength(100)]
    public string? DisplayedScope { get; init; }

    [StringLength(500)]
    public string? Reason { get; init; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (Approve is false && string.IsNullOrWhiteSpace(Reason))
        {
            yield return new ValidationResult("A rejection reason is required.", [nameof(Reason)]);
        }
    }
}
