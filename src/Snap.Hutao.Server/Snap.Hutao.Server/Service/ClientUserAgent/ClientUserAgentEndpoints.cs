// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Routing;
using Snap.Hutao.Server.Controller.Filter;

namespace Snap.Hutao.Server.Service.ClientUserAgent;

internal static class ClientUserAgentEndpoints
{
    public static IEnumerable<(string Id, bool DesktopBranchOnly)> List(EndpointDataSource source)
    {
        foreach (RouteEndpoint endpoint in source.Endpoints.OfType<RouteEndpoint>())
        {
            if (endpoint.Metadata.GetMetadata<ValidateClientUserAgentAttribute>() is not { } validation
                || endpoint.Metadata.GetMetadata<IHttpMethodMetadata>() is not { } methods)
            {
                continue;
            }

            foreach (string method in methods.HttpMethods)
            {
                yield return (BuildId(method, endpoint), validation.DesktopBranchOnly);
            }
        }
    }

    public static string GetId(HttpContext context)
    {
        RouteEndpoint endpoint = (RouteEndpoint)context.GetEndpoint()!;
        IReadOnlyList<string> methods = endpoint.Metadata.GetRequiredMetadata<IHttpMethodMetadata>().HttpMethods;
        string method = methods.Count == 1 ? methods[0] : methods.First(method => string.Equals(method, context.Request.Method, StringComparison.OrdinalIgnoreCase));
        return BuildId(method, endpoint);
    }

    private static string BuildId(string method, RouteEndpoint endpoint)
    {
        return $"{method.ToUpperInvariant()} /{endpoint.RoutePattern.RawText!.TrimStart('/')}";
    }
}
