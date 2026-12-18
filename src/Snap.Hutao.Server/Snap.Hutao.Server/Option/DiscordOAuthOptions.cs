// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Option;

public sealed class DiscordOAuthOptions
{
    public string ClientId { get; set; } = string.Empty;

    public string ClientSecret { get; set; } = string.Empty;

    public string RedirectUri { get; set; } = string.Empty;

    public bool RegistrationEnabled { get; set; }

    internal bool Configured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(ClientSecret)
        && Uri.TryCreate(RedirectUri, UriKind.Absolute, out Uri? redirect)
        && redirect.Scheme == Uri.UriSchemeHttps && redirect.UserInfo.Length == 0 && redirect.Fragment.Length == 0
        && redirect.PathAndQuery == "/OAuth/Callback/Discord";
}
