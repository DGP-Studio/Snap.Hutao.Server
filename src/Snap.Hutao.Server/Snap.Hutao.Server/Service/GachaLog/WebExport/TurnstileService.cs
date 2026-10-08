// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Option;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public sealed class TurnstileService
{
    private readonly HttpClient httpClient;
    private readonly GachaWebExportOptions options;

    public TurnstileService(HttpClient httpClient, AppOptions appOptions)
    {
        this.httpClient = httpClient;
        options = appOptions.GachaWebExport;
    }

    public async Task<bool> VerifyAsync(string token, CancellationToken cancellationToken)
    {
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
                && root.TryGetProperty("action", out JsonElement action) && action.GetString() == ExportSecurity.TurnstileAction
                && root.TryGetProperty("hostname", out JsonElement hostname)
                && options.AllowedHostnames.Contains(hostname.GetString(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or OperationCanceledException or InvalidOperationException)
        {
            return false;
        }
    }
}
