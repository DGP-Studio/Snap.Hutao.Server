// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebCapturingRadiance
{
    internal const string IncompleteHistory = nameof(IncompleteHistory);
    internal const string UnknownClassification = nameof(UnknownClassification);
    internal const string NoCharacterHistory = nameof(NoCharacterHistory);
    internal const string MetadataUnavailable = nameof(MetadataUnavailable);

    public required string Availability { get; init; }

    public int? Counter { get; init; }

    public bool? Guaranteed { get; init; }

    public int? NextFiveStarFeaturedPercent { get; init; }
}
