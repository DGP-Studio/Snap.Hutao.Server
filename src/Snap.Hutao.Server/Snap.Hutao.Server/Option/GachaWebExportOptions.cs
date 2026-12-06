// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Option;

public sealed class GachaWebExportOptions
{
    public bool Enabled { get; set; }

    public string SiteKey { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    public string[] AllowedHostnames { get; set; } = [];

    public string[] TrustedProxies { get; set; } = [];
}
