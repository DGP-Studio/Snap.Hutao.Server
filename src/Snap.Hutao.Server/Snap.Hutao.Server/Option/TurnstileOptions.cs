// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Option;

public sealed class TurnstileOptions
{
    public bool Enabled { get; set; } = true;

    public string SiteKey { get; set; } = string.Empty;

    public string SecretKey { get; set; } = string.Empty;

    public string[] AllowedHostnames { get; set; } = [];

    public bool HasConfiguration => !string.IsNullOrEmpty(SiteKey) || !string.IsNullOrEmpty(SecretKey) || AllowedHostnames.Length > 0;

    public bool IsAvailable => !string.IsNullOrWhiteSpace(SiteKey)
        && !string.IsNullOrWhiteSpace(SecretKey)
        && AllowedHostnames.Length > 0
        && AllowedHostnames.All(host => Uri.CheckHostName(host) != UriHostNameType.Unknown);
}
