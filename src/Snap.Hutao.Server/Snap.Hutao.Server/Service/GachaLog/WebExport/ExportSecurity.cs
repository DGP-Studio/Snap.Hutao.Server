// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Option;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public static class ExportSecurity
{
    public const string TokenHeader = "X-Gacha-Export-Token";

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
        return ClientIpAddress.Resolve(context, options.TrustedProxies);
    }
}
