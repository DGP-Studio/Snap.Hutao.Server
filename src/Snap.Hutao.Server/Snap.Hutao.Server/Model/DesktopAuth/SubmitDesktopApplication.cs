// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.DesktopAuth;

public sealed class SubmitDesktopApplication
{
    public Guid SubmissionId { get; init; }

    [Required]
    public RegisterDesktopApplication Application { get; init; } = default!;
}
