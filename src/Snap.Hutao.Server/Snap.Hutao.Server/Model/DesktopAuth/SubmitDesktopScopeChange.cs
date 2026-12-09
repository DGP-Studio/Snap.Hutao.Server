// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.DesktopAuth;

public sealed class SubmitDesktopScopeChange
{
    public Guid SubmissionId { get; init; }

    [Required]
    public string Scope { get; init; } = default!;
}
