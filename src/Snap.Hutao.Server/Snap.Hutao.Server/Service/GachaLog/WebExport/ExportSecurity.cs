// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Option;
using System.Net;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public static class ExportSecurity
{
    public const string TokenHeader = "X-Gacha-Export-Token";
    public const string TurnstileAction = "gacha_export";

    public static string CreateToken()
    {
        return Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(32));
    }

    public static string Hash(string value)
    {
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
    }

    public static string HashCode(string secret, string requestId, string code)
    {
        return Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), Encoding.UTF8.GetBytes($"{requestId}:{code}")));
    }

    public static bool IsToken(string? token)
    {
        return token is { Length: 64 } && token.All(character => character is >= '0' and <= '9' or >= 'a' and <= 'f');
    }

    public static string GetClientIp(HttpContext context, GachaWebExportOptions options)
    {
        IPAddress? peer = context.Connection.RemoteIpAddress;
        if (peer is null)
        {
            return "unknown";
        }

        if (peer.IsIPv4MappedToIPv6)
        {
            peer = peer.MapToIPv4();
        }

        bool trusted = options.TrustedProxies.Any(value =>
            (IPAddress.TryParse(value, out IPAddress? address) && address.Equals(peer))
            || (IPNetwork.TryParse(value, out IPNetwork network) && network.Contains(peer)));

        // The ingress must overwrite X-Real-IP; arbitrary forwarded chains are never accepted.
        if (trusted && context.Request.Headers.TryGetValue("X-Real-IP", out var values)
            && values.Count == 1 && IPAddress.TryParse(values[0], out IPAddress? forwarded))
        {
            return (forwarded.IsIPv4MappedToIPv6 ? forwarded.MapToIPv4() : forwarded).ToString();
        }

        return peer.ToString();
    }
}
