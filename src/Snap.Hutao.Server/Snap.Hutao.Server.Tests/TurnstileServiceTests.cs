// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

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
    [InlineData(TurnstileService.LoginAction)]
    [InlineData(TurnstileService.RedeemAction)]
    public async Task EachActionRequiresItsOwnSuccessfulHostnameBoundToken(string action)
    {
        using ExportTestEnvironment environment = new();
        environment.Options.GachaWebExport.Enabled = false;
        environment.Handler.Payload = JsonSerializer.Serialize(new { success = true, hostname = "export.example.com", action });
        TurnstileService service = new(new HttpClient(environment.Handler), environment.Settings);
        Assert.True(await service.VerifyAsync("synthetic-turnstile-token", action));
        Assert.False(await service.VerifyAsync("synthetic-turnstile-token", action == TurnstileService.GachaExportAction ? TurnstileService.RedeemAction : TurnstileService.GachaExportAction));
        Assert.False(await service.VerifyAsync(null, action));
    }

    [Fact]
    public async Task UnifiedConfigurationOverridesLegacyKeysWithoutCombiningPartialConfigurations()
    {
        using ExportTestEnvironment environment = new();
        Assert.True((await environment.Settings.ReadAsync(default))?.CanProceed);
        environment.Options.Turnstile.SiteKey = "new-site";
        Assert.False(environment.Options.GetTurnstileOptions().IsAvailable);
        Assert.False((await environment.Settings.ReadAsync(default))?.CanProceed);
        TurnstileService service = new(new HttpClient(environment.Handler), environment.Settings);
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
        using ExportTestEnvironment environment = new();
        using HttpClient client = new(new FailingHandler(failure));
        TurnstileService service = new(client, environment.Settings);
        Assert.False(await service.VerifyAsync("synthetic-turnstile-token", TurnstileService.RedeemAction));
    }

    [Fact]
    public async Task DeploymentSwitchAllowsBootstrapUntilAMaintainerSavesThePolicy()
    {
        using ExportTestEnvironment environment = new();
        environment.Options.Turnstile.Enabled = false;
        TurnstileService service = new(new HttpClient(environment.Handler), environment.Settings);
        TurnstilePolicy inherited = Assert.IsType<TurnstilePolicy>(await environment.Settings.ReadAsync(default));
        Assert.False(inherited.Required);
        Assert.True(await service.VerifyAsync(null, TurnstileService.LoginAction));
        Assert.Equal(TurnstileUpdateResult.Saved, await environment.Settings.UpdateAsync(new()
        {
            Enabled = true,
            Revision = inherited.Revision,
            SiteKey = "test-site",
            AllowedHostnames = ["export.example.com"],
        }, default));
        Assert.False(await service.VerifyAsync(null, TurnstileService.LoginAction));
        Assert.Equal(0, environment.Handler.Calls);
        environment.Options.GachaWebExport.SecretKey = "rotated-deployment-secret";
        TurnstilePolicy saved = Assert.IsType<TurnstilePolicy>(await environment.Settings.ReadAsync(default));
        Assert.Equal("test-secret", saved.Widget.SecretKey);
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
