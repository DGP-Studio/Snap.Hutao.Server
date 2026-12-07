// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.WebUtilities;
using Snap.Hutao.Server.Model.DesktopAuth;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace Snap.Hutao.Server.Service.DesktopAuth;

/// <summary>
/// Validates public desktop application requests and formats their authorization parameters.
/// </summary>
internal static partial class DesktopProtocol
{
    internal const string ApiPath = "/api/desktop-auth";
    internal const string PagePath = "/desktop-authorize/";
    internal const string AccessPrefix = "hda_";
    internal const string RefreshPrefix = "hdr_";

    private static readonly (string Name, DesktopScope Value)[] Scopes =
    [
        ("identity", DesktopScope.Identity),
        ("gacha.read", DesktopScope.GachaRead),
        ("gacha.upload", DesktopScope.GachaUpload),
    ];

    internal static string FormatScope(DesktopScope scope)
    {
        return string.Join(' ', Scopes.Where(item => scope.HasFlag(item.Value)).Select(item => item.Name));
    }

    internal static bool TryParseScope(string? value, out DesktopScope scope)
    {
        scope = 0;
        if (value is null || value.Length > 100)
        {
            return false;
        }

        foreach (string name in value.Split(' '))
        {
            DesktopScope flag = Scopes.FirstOrDefault(item => item.Name == name).Value;
            if (flag == 0 || scope.HasFlag(flag))
            {
                return false;
            }

            scope |= flag;
        }

        return scope != 0;
    }

    internal static bool TryGetRegisteredRedirect(string? value, bool portRequired, out string registered)
    {
        registered = string.Empty;
        if (value is null or { Length: > 206 })
        {
            return false;
        }

        Match match = LoopbackRedirectPattern().Match(value);
        if (!match.Success || !Uri.TryCreate(value, UriKind.Absolute, out Uri? uri))
        {
            return false;
        }

        Group port = match.Groups["port"];
        string path = match.Groups["path"].Value;
        if (port.Success != portRequired || !string.Equals(path, uri.AbsolutePath, StringComparison.Ordinal))
        {
            return false;
        }

        registered = "http://" + match.Groups["host"].Value + path;
        return registered.Length <= 200;
    }

    internal static bool IsHandle(string? value)
    {
        return value is { Length: 43 } && Base64UrlPattern().IsMatch(value);
    }

    internal static bool IsState(string? value)
    {
        return value is { Length: >= 22 and <= 128 } && Base64UrlPattern().IsMatch(value);
    }

    internal static bool IsVerifier(string? value)
    {
        return value is { Length: >= 43 and <= 128 } && VerifierPattern().IsMatch(value);
    }

    internal static bool VerifyChallenge(string verifier, string challenge)
    {
        string hash = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        return CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(challenge));
    }

    internal static string NewSecret()
    {
        return WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    }

    internal static string Hash(string secret)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(secret)));
    }

    [GeneratedRegex(@"\Ahttp://(?<host>127\.0\.0\.1|\[::1\])(?::(?<port>[1-9][0-9]{0,4}))?(?<path>/[A-Za-z0-9._~/-]*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex LoopbackRedirectPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9_-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex Base64UrlPattern();

    [GeneratedRegex(@"\A[A-Za-z0-9._~-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex VerifierPattern();
}
