// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Service.WebPortal;

public static class WebPortalRoutes
{
    private static readonly FrozenSet<string> AccountPages = new[]
    {
        "account/",
        "account/redeem/",
        "account/gacha-export/",
        "account/developer-license/",
        "account/maintenance/user-agent/",
        "account/maintenance/turnstile/",
    }.ToFrozenSet(StringComparer.Ordinal);

    public static string GetLocale(string? locale)
    {
        return string.Equals(locale, "en", StringComparison.Ordinal) ? "en" : "zh-CN";
    }

    public static string GetDestination(string? locale, string? returnTo)
    {
        string prefix = $"/{GetLocale(locale)}/";
        return returnTo is not null && returnTo.StartsWith(prefix, StringComparison.Ordinal)
            && AccountPages.Contains(returnTo[prefix.Length..])
            ? returnTo
            : prefix + "account/";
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
                "/" => string.Empty,
                "/index.html" => "account/developer-license/",
                "/redeem.html" => "account/redeem/",
                "/gacha-export.html" => "account/gacha-export/",
                "/admin/user-agent.html" => "account/maintenance/user-agent/",
                _ => null,
            };

            if (page is null)
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Redirect($"/{GetLocale(context.Request.Cookies["NEXT_LOCALE"])}/{page}");
        });
    }
}
