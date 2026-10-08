// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Turnstile;
using System.Net;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Server.Tests;

public sealed class TurnstileServiceTests
{
    [Theory]
    [InlineData(TurnstileService.GachaExportAction)]
    [InlineData(TurnstileService.LicenseApplicationAction)]
    [InlineData(TurnstileService.RedeemAction)]
    public async Task EachActionRequiresItsOwnSuccessfulHostnameBoundToken(string action)
    {
        using ExportTestEnvironment environment = new();
        environment.Options.GachaWebExport.Enabled = false;
        environment.Handler.Payload = JsonSerializer.Serialize(new { success = true, hostname = "export.example.com", action });
        TurnstileService service = new(new HttpClient(environment.Handler), environment.Options);
        Assert.True(await service.VerifyAsync("synthetic-turnstile-token", action));
        Assert.False(await service.VerifyAsync("synthetic-turnstile-token", action == TurnstileService.GachaExportAction ? TurnstileService.RedeemAction : TurnstileService.GachaExportAction));
        Assert.False(await service.VerifyAsync(null, action));
    }

    [Fact]
    public async Task UnifiedConfigurationOverridesLegacyKeysWithoutCombiningPartialConfigurations()
    {
        using ExportTestEnvironment environment = new();
        Assert.True(environment.Options.IsGachaWebExportAvailable);
        environment.Options.Turnstile.SiteKey = "new-site";
        Assert.False(environment.Options.GetTurnstileOptions().IsAvailable);
        Assert.False(environment.Options.IsGachaWebExportAvailable);
        TurnstileService service = new(new HttpClient(environment.Handler), environment.Options);
        Assert.False(await service.VerifyAsync("synthetic-turnstile-token", TurnstileService.GachaExportAction));
        environment.Options.Turnstile.SecretKey = "new-secret";
        environment.Options.Turnstile.AllowedHostnames = ["new.example.com"];
        Assert.False(await service.VerifyAsync("synthetic-turnstile-token", TurnstileService.GachaExportAction));
        environment.Handler.Payload = """{"success":true,"hostname":"new.example.com","action":"gacha_export"}""";
        Assert.True(await service.VerifyAsync("synthetic-turnstile-token", TurnstileService.GachaExportAction));
    }

    [Theory]
    [InlineData("network")]
    [InlineData("timeout")]
    [InlineData("http")]
    public async Task DependencyFailuresRejectInsteadOfThrowingOrAllowingTheRequest(string failure)
    {
        AppOptions options = new() { Turnstile = new() { SiteKey = "test-site", SecretKey = "test-secret", AllowedHostnames = ["export.example.com"] } };
        using HttpClient client = new(new FailingHandler(failure));
        TurnstileService service = new(client, options);
        Assert.False(await service.VerifyAsync("synthetic-turnstile-token", TurnstileService.RedeemAction));
    }

    private sealed class FailingHandler(string failure) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Equal(string.Empty, request.RequestUri!.Query);
            return failure switch
            {
                "network" => throw new HttpRequestException("Synthetic failure"),
                "timeout" => throw new TaskCanceledException("Synthetic timeout"),
                _ => Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)),
            };
        }
    }
}
