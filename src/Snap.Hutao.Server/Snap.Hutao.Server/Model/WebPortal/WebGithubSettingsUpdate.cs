// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebGithubSettingsUpdate
{
    [Required]
    public bool? Enabled { get; init; }

    [Required]
    public Guid? Revision { get; init; }
}
