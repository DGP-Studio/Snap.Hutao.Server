// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Sentry;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.WebPortal;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public static class ExportTelemetry
{
    public static SentryEvent? FilterEvent(SentryEvent sentryEvent)
    {
        return FilterRequest(sentryEvent.Request) ? null : sentryEvent;
    }

    public static SentryTransaction? FilterTransaction(SentryTransaction transaction)
    {
        return FilterRequest(transaction.Request) ? null : transaction;
    }

    private static bool FilterRequest(SentryRequest? request)
    {
        if (request is null)
        {
            return false;
        }

        foreach (string header in request.Headers.Keys.Where(key => string.Equals(key, ExportSecurity.TokenHeader, StringComparison.OrdinalIgnoreCase)
            || string.Equals(key, WebPortalAuthentication.AntiforgeryHeader, StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            request.Headers.Remove(header);
        }

        foreach (string header in request.Headers.Keys.Where(key => string.Equals(key, "Cookie", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            if (request.Headers[header].Contains("__Host-Hutao", StringComparison.Ordinal))
            {
                request.Headers.Remove(header);
            }
        }

        string url = Uri.UnescapeDataString(request.Url ?? string.Empty);
        return url.Contains("/GachaLog/WebExport", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/AbyssBackup", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/GachaLog/Entries", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/GachaLog/Retrieve", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/Accession/", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/OAuth/Register", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/OAuth/Auth", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/OAuth/Callback/", StringComparison.OrdinalIgnoreCase)
            || url.Contains("/Redeem/Use", StringComparison.OrdinalIgnoreCase)
            || url.Contains(WebPortalAuthentication.ApiPath, StringComparison.OrdinalIgnoreCase)
            || url.Contains(DesktopProtocol.ApiPath, StringComparison.OrdinalIgnoreCase)
            || url.Contains(DesktopProtocol.PagePath, StringComparison.OrdinalIgnoreCase)
            || url.Contains(ClientUserAgentAdminAuthentication.ApiPath, StringComparison.OrdinalIgnoreCase);
    }
}
