// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

if (!OperatingSystem.IsWindows())
{
    Console.Error.WriteLine("This sample uses Windows DPAPI to store credentials.");
    return 1;
}

bool signIn = args.Length >= 3 && args[2] == "sign-in";
bool includeProfile = signIn && args.Contains("--profile");
bool allowDelete = signIn && args.Contains("--allow-delete");
int signInLength = 3 + (includeProfile ? 1 : 0) + (allowDelete ? 1 : 0);
if (args.Length < 3 || (signIn ? args.Length != signInLength : args.Length > 4)
    || !Uri.TryCreate(args[0], UriKind.Absolute, out Uri? origin)
    || origin.Scheme != Uri.UriSchemeHttps || origin.AbsolutePath != "/" || origin.Query.Length != 0
    || origin.Fragment.Length != 0 || origin.UserInfo.Length != 0 || !Guid.TryParse(args[1], out Guid applicationId))
{
    Console.Error.WriteLine("Usage: DesktopAuthorization https://hutao.example <client-id> sign-in [--profile] [--allow-delete]|me|profile|entries|read <uid>|upload <file>|upload-status|export <uid>|delete <uid>");
    return 1;
}

const string Api = "/api/desktop-auth/";
// This sample receives the callback on an HTTP loopback listener. Apps using a custom URI scheme receive it through the OS instead.
const string CallbackPath = "/hutao/callback";
using HttpClient http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { BaseAddress = origin };
string clientId = applicationId.ToString("D");
string storageDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HutaoDesktopAuthorizationSample");
Directory.CreateDirectory(storageDirectory);
string storageKey = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(origin.AbsoluteUri + clientId)));
string sessionPath = Path.Combine(storageDirectory, storageKey + ".json");
IDataProtector protector = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(storageDirectory, "keys")),
    builder => builder.ProtectKeysWithDpapi()).CreateProtector("desktop-session", storageKey);

try
{
    // Keep one process from rotating the same stored refresh token while another is using it.
    using FileStream sessionLock = new(sessionPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    if (signIn)
    {
        StoreSession(await SignInAsync());
        Console.WriteLine("Authorization complete. Try 'me' or 'entries'.");
        return 0;
    }

    switch (args[2])
    {
        case "me":
            await PrintAsync("me");
            break;
        case "profile":
            await PrintAsync("profile");
            break;
        case "entries":
            await PrintAsync("gacha/entries");
            break;
        case "read" when args.Length == 4:
            await ReadArchiveAsync(args[3]);
            break;
        case "upload-status":
            await PrintAsync("gacha/upload-status");
            break;
        case "export" when args.Length == 4:
            using (JsonContent body = JsonContent.Create(new { Uids = new[] { args[3] } }))
            using (HttpResponseMessage response = await SendAuthorizedAsync(HttpMethod.Post, "gacha/export", body))
            {
                if (response.StatusCode == HttpStatusCode.RequestEntityTooLarge)
                {
                    Console.Error.WriteLine("Archive exceeds the file export limit. Use read <uid> to download all records in pages.");
                    return 1;
                }

                if (response.StatusCode == HttpStatusCode.TooManyRequests)
                {
                    Console.Error.WriteLine(response.Headers.RetryAfter?.Delta is TimeSpan delay
                        ? $"Export is busy. Retry after {delay.TotalSeconds} seconds."
                        : "Export is busy. Retry later.");
                    return 1;
                }

                response.EnsureSuccessStatusCode();
                Console.WriteLine(await response.Content.ReadAsStringAsync());
            }

            break;
        case "delete" when args.Length == 4 && args[3].Length > 0 && args[3].All(char.IsAsciiDigit):
            using (HttpResponseMessage response = await SendAuthorizedAsync(HttpMethod.Delete, "gacha/records/" + args[3]))
            {
                response.EnsureSuccessStatusCode();
                Console.WriteLine("No cloud backup remains for the specified UID.");
            }

            break;
        case "upload" when args.Length == 4:
            using (Stream input = File.OpenRead(args[3]))
            using (StreamContent body = new(input))
            {
                body.Headers.ContentType = new MediaTypeHeaderValue("application/json");
                using HttpResponseMessage response = await SendAuthorizedAsync(HttpMethod.Post, "gacha/records", body);
                response.EnsureSuccessStatusCode();
                Console.WriteLine(await response.Content.ReadAsStringAsync());
            }

            break;
        default:
            Console.Error.WriteLine("Specify a supported command and its required arguments.");
            return 1;
    }

    return 0;
}
catch (Exception error) when (error is HttpRequestException or InvalidOperationException or IOException or CryptographicException
    or TimeoutException or System.ComponentModel.Win32Exception)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

async Task<TokenReply> SignInAsync()
{
    string state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    string verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
    string challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    TaskCompletionSource<string?> completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
    builder.Logging.ClearProviders();
    builder.WebHost.ConfigureKestrel(options => options.Listen(IPAddress.Loopback, 0));
    await using WebApplication listener = builder.Build();
    listener.MapGet(CallbackPath, (HttpContext context) =>
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        var parameters = context.Request.Query;
        if (parameters["state"].Count != 1 || !string.Equals(parameters["state"], state, StringComparison.Ordinal))
        {
            return Results.BadRequest("This callback does not match the current sign-in.");
        }

        if (parameters["error"] == "access_denied")
        {
            completed.TrySetResult(null);
            return Results.Text("Authorization cancelled. You can close this tab.");
        }

        if (parameters["code"].Count != 1 || parameters["code"].ToString().Length != 43)
        {
            return Results.BadRequest("No valid authorization code was received.");
        }

        completed.TrySetResult(parameters["code"].ToString());
        return Results.Text("Authorization received. Return to the desktop application.");
    });
    await listener.StartAsync();

    string redirectUri = listener.Urls.Single() + CallbackPath;
    string authorize = QueryHelpers.AddQueryString(new Uri(origin, Api + "authorize").AbsoluteUri, new Dictionary<string, string?>
    {
        ["response_type"] = "code",
        ["client_id"] = clientId,
        ["redirect_uri"] = redirectUri,
        ["scope"] = "identity gacha.read gacha.upload"
            + (includeProfile ? " profile" : string.Empty)
            + (allowDelete ? " gacha.delete" : string.Empty),
        ["state"] = state,
        ["code_challenge"] = challenge,
        ["code_challenge_method"] = "S256",
    });
    using Process? browser = Process.Start(new ProcessStartInfo(authorize) { UseShellExecute = true });
    Console.WriteLine("Complete authorization in your system browser.");

    string? code = await completed.Task.WaitAsync(TimeSpan.FromMinutes(10));
    await listener.StopAsync();
    if (code is null)
    {
        throw new InvalidOperationException("Authorization was cancelled.");
    }

    return await PostTokenAsync(new()
    {
        ["grant_type"] = "authorization_code",
        ["client_id"] = clientId,
        ["redirect_uri"] = redirectUri,
        ["code"] = code,
        ["code_verifier"] = verifier,
    });
}

async Task<StoredSession> GetSessionAsync()
{
    if (!File.Exists(sessionPath))
    {
        throw new InvalidOperationException("Run sign-in first.");
    }

    string protectedSession = File.ReadAllText(sessionPath);
    StoredSession session = JsonSerializer.Deserialize<StoredSession>(protector.Unprotect(protectedSession))!;
    if (session.ExpiresAt > DateTimeOffset.UtcNow.AddSeconds(15))
    {
        return session;
    }

    // A one-use refresh token must not survive a crash or a lost refresh response.
    File.Delete(sessionPath);
    TokenReply reply = await PostTokenAsync(new()
    {
        ["grant_type"] = "refresh_token",
        ["client_id"] = clientId,
        ["refresh_token"] = session.RefreshToken,
    }, protectedSession);
    return StoreSession(reply);
}

async Task<TokenReply> PostTokenAsync(Dictionary<string, string> parameters, string? sessionToPreserveOnRateLimit = null)
{
    using FormUrlEncodedContent content = new(parameters);
    using HttpResponseMessage response = await http.PostAsync(Api + "token", content);
    if (await IsTokenRateLimitAsync(response))
    {
        // Hutao Cloud returns this response before it attempts to use the token or code.
        if (sessionToPreserveOnRateLimit is not null)
        {
            SaveProtectedSession(sessionToPreserveOnRateLimit);
        }

        throw new InvalidOperationException($"Hutao Cloud rate limited this request. Retry after {response.Headers.RetryAfter} seconds.");
    }

    if (response.StatusCode == HttpStatusCode.BadRequest)
    {
        throw new InvalidOperationException("The authorization has expired or is invalid. Run sign-in again.");
    }

    response.EnsureSuccessStatusCode();
    return await response.Content.ReadFromJsonAsync<TokenReply>() ?? throw new InvalidOperationException("The token response was empty.");
}

static async Task<bool> IsTokenRateLimitAsync(HttpResponseMessage response)
{
    if (response.StatusCode != HttpStatusCode.TooManyRequests || response.Headers.RetryAfter?.Delta is null
        || response.Content.Headers.ContentType?.MediaType != "application/json")
    {
        return false;
    }

    try
    {
        JsonElement payload = await response.Content.ReadFromJsonAsync<JsonElement>();
        return payload.ValueKind == JsonValueKind.Object && payload.TryGetProperty("error", out JsonElement error)
            && error.ValueKind == JsonValueKind.String && error.GetString() == "slow_down";
    }
    catch (JsonException)
    {
        return false;
    }
}

StoredSession StoreSession(TokenReply reply)
{
    StoredSession session = new()
    {
        AccessToken = reply.AccessToken,
        RefreshToken = reply.RefreshToken,
        ExpiresAt = DateTimeOffset.UtcNow.AddSeconds(reply.ExpiresIn),
    };
    SaveProtectedSession(protector.Protect(JsonSerializer.Serialize(session)));
    return session;
}

void SaveProtectedSession(string protectedSession)
{
    string temporary = sessionPath + ".tmp";
    File.WriteAllText(temporary, protectedSession);
    File.Move(temporary, sessionPath, overwrite: true);
}

async Task PrintAsync(string path)
{
    using HttpResponseMessage response = await SendAuthorizedAsync(HttpMethod.Get, path);
    response.EnsureSuccessStatusCode();
    Console.WriteLine(await response.Content.ReadAsStringAsync());
}

async Task ReadArchiveAsync(string uid)
{
    string path = "gacha/records/" + Uri.EscapeDataString(uid);
    string? cursor = null;
    do
    {
        using HttpResponseMessage response = await SendAuthorizedAsync(HttpMethod.Get, cursor is null ? path : QueryHelpers.AddQueryString(path, "beforeId", cursor));
        response.EnsureSuccessStatusCode();
        using JsonDocument page = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        foreach (JsonElement item in page.RootElement.GetProperty("Items").EnumerateArray())
        {
            Console.WriteLine(JsonSerializer.Serialize(item));
        }

        cursor = page.RootElement.TryGetProperty("NextBeforeId", out JsonElement next) ? next.GetString() : null;
    }
    while (cursor is not null);
}

async Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string path, HttpContent? content = null)
{
    StoredSession session = await GetSessionAsync();
    using HttpRequestMessage request = new(method, Api + path) { Content = content };
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
    return await http.SendAsync(request);
}
