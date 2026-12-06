// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using System.Net;

namespace Snap.Hutao.Server.Core;

public static class ClientIpAddress
{
    public static string Resolve(HttpContext context, IReadOnlyList<string> trustedProxies)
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

        bool trusted = trustedProxies.Any(value =>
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
