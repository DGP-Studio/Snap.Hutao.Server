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

        peer = Normalize(peer);
        bool trusted = trustedProxies.Any(value => MatchesProxy(value, peer));

        // The ingress must overwrite X-Real-IP; arbitrary forwarded chains are never accepted.
        if (trusted && context.Request.Headers.TryGetValue("X-Real-IP", out var values)
            && values.Count == 1 && IPAddress.TryParse(values[0], out IPAddress? forwarded))
        {
            return Normalize(forwarded).ToString();
        }

        return peer.ToString();
    }

    private static bool MatchesProxy(string value, IPAddress peer)
    {
        if (IPAddress.TryParse(value, out IPAddress? address))
        {
            return Normalize(address).Equals(peer);
        }

        if (!IPNetwork.TryParse(value, out IPNetwork network))
        {
            return false;
        }

        if (network.BaseAddress.IsIPv4MappedToIPv6 && network.PrefixLength >= 96)
        {
            network = new(network.BaseAddress.MapToIPv4(), network.PrefixLength - 96);
        }

        return network.Contains(peer);
    }

    private static IPAddress Normalize(IPAddress address)
    {
        return address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
    }
}
