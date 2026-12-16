// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.DesktopAuth;

public sealed class DesktopConsent
{
    public bool Approve { get; set; }

    public int UserId { get; set; }

    [StringLength(100)]
    public string? DisplayedScope { get; init; }
}
