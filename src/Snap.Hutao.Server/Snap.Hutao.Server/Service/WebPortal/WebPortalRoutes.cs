// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Service.DesktopAuth;

namespace Snap.Hutao.Server.Service.WebPortal;

public static class WebPortalRoutes
{
    private static readonly FrozenSet<string> AccountPages = new[]
    {
        "account/",
        "account/profile/",
        "account/redeem/",
        "account/gacha-export/",
        "account/developer-license/",
        "account/maintenance/user-agent/",
        "account/maintenance/turnstile/",
        "account/maintenance/settings/",
        "account/maintenance/users/",
        "account/maintenance/user-activity/",
        "account/maintenance/desktop-applications/",
        "account/maintenance/developer-licenses/",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static string GetDestination(string? returnTo)
    {
        string? destination = returnTo;
        if (destination?.StartsWith("/zh-CN/", StringComparison.Ordinal) == true)
        {
            destination = destination["/zh-CN".Length..];
        }
        else if (destination?.StartsWith("/en/", StringComparison.Ordinal) == true)
        {
            destination = destination["/en".Length..];
        }

        const string desktopRequest = DesktopProtocol.PagePath + "?request=";
        if (destination?.StartsWith(desktopRequest, StringComparison.Ordinal) == true
            && DesktopProtocol.IsConsentRequestId(destination[desktopRequest.Length..]))
        {
            return destination;
        }

        return destination is not null && destination.StartsWith("/", StringComparison.Ordinal)
            && AccountPages.Contains(destination[1..])
            ? destination
            : "/account/";
    }

    public static IApplicationBuilder UseWebPortalRedirects(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            string? page = context.Request.Path.Value?.ToLowerInvariant() switch
            {
                "/index.html" => "account/developer-license/",
                "/redeem.html" => "account/redeem/",
                "/gacha-export.html" => "account/gacha-export/",
                "/admin/user-agent.html" => "account/maintenance/user-agent/",
                "/bettergi-cloud.png" => "kirara-cloud.png",
                _ => null,
            };

            if (page is null)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Redirect("/" + page);
        });
    }
}
