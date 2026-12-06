// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Option;

public sealed class WebPortalOptions
{
    public string? DataProtectionKeyPath { get; set; }

    public string[] TrustedProxies { get; set; } = [];
}
