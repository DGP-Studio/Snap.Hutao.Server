// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Sentry;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class ExportTelemetryTests
{
    [Theory]
    [InlineData("https://example.com/GachaLog/WebExport/SendCode")]
    [InlineData("https://example.com/gachalog/webexport/verifycode")]
    [InlineData("https://example.com/GachaLog/WebExport/Download")]
    [InlineData("https://example.com/GachaLog/Entries")]
    [InlineData("https://example.com/GachaLog/Retrieve")]
    [InlineData("https://example.com/AbyssBackup/Upload")]
    [InlineData("https://example.com/%41byssbackup/Retrieve")]
    [InlineData("https://example.com/GachaLog/%57ebExport/SendCode")]
    [InlineData("https://example.com/Accession/ApplyOpenSourceLicense")]
    [InlineData("https://example.com/Accession/ApproveOpenSourceLicense")]
    [InlineData("https://example.com/Redeem/Use")]
    [InlineData("https://example.com/OAuth/Auth")]
    [InlineData("https://example.com/OAuth/Register")]
    [InlineData("https://example.com/OAuth/Callback/GitHub")]
    [InlineData("https://example.com/admin/user-agent/api/login")]
    [InlineData("https://example.com/admin/user-agent/api/rules")]
    public void ExportEventsAreDropped(string url)
    {
        SentryEvent sentryEvent = new() { Request = new() { Url = url, Data = "synthetic sensitive body" } };
        Assert.Null(ExportTelemetry.FilterEvent(sentryEvent));
    }

    [Fact]
    public void OtherEventsRemainButExportHeaderIsRemovedCaseInsensitively()
    {
        SentryEvent sentryEvent = new() { Request = new() { Url = "https://example.com/other" } };
        sentryEvent.Request.Headers["x-gacha-export-token"] = "synthetic-test-credential";
        sentryEvent.Request.Headers["x-hutao-csrf"] = "synthetic-test-form-token";
        sentryEvent.Request.Headers["Accept"] = "application/json";
        Assert.Same(sentryEvent, ExportTelemetry.FilterEvent(sentryEvent));
        Assert.Single(sentryEvent.Request.Headers);
        Assert.True(sentryEvent.Request.Headers.ContainsKey("Accept"));
    }
}
