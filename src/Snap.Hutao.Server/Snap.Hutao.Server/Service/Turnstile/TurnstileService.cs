// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Option;

namespace Snap.Hutao.Server.Service.Turnstile;

public sealed class TurnstileService
{
    public const string GachaExportAction = "gacha_export";
    public const string LicenseApplicationAction = "license_application";
    public const string LoginAction = "web_login";
    public const string PasswordResetAction = "web_password_reset";
    public const string RedeemAction = "redeem";

    private readonly HttpClient httpClient;
    private readonly TurnstileSettingsService settings;

    public TurnstileService(HttpClient httpClient, TurnstileSettingsService settings)
    {
        this.httpClient = httpClient;
        this.settings = settings;
    }

    public async Task<bool> VerifyAsync(string? token, string expectedAction, CancellationToken cancellationToken = default)
    {
        TurnstilePolicy? policy = await settings.ReadAsync(cancellationToken).ConfigureAwait(false);
        if (policy is null)
        {
            return false;
        }

        if (!policy.Required)
        {
            return true;
        }

        TurnstileOptions options = policy.Widget;
        if (!options.IsAvailable || string.IsNullOrWhiteSpace(token) || token.Length > 2048)
        {
            return false;
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            using FormUrlEncodedContent content = new(new Dictionary<string, string>
            {
                ["secret"] = options.SecretKey,
                ["response"] = token,
            });
            using HttpResponseMessage response = await httpClient.PostAsync("https://challenges.cloudflare.com/turnstile/v0/siteverify", content, timeout.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return false;
            }

            using JsonDocument document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false), cancellationToken: timeout.Token).ConfigureAwait(false);
            JsonElement root = document.RootElement;
            return root.TryGetProperty("success", out JsonElement success) && success.ValueKind == JsonValueKind.True
                && root.TryGetProperty("action", out JsonElement action) && action.GetString() == expectedAction
                && root.TryGetProperty("hostname", out JsonElement hostname)
                && options.AllowedHostnames.Contains(hostname.GetString(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
    }
}
