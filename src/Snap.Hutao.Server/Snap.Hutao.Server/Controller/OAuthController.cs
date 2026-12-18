// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Github;
using Snap.Hutao.Server.Model.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.Discord;
using Snap.Hutao.Server.Service.Github;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;
using System.Globalization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(GroupName = "OAuth")]
public class OAuthController : ControllerBase
{
    private const int StateNonceLength = 12;
    private const int StateTagLength = 16;

    private readonly IServiceProvider serviceProvider;
    private readonly AppDbContext appDbContext;
    private readonly AppOptions appOptions;

    public OAuthController(IServiceProvider serviceProvider)
    {
        this.serviceProvider = serviceProvider;
        this.appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        this.appOptions = serviceProvider.GetRequiredService<AppOptions>();
    }

    [HttpGet("Auth")]
    [SwaggerOperation(Summary = "开始 GitHub 登录或绑定", Description = """
        提供 provider、device_id、device_name、device_os 和桌面回调地址。
        注册使用 POST /OAuth/Register。
        绑定已有通行证时，先提供该账号的有效 Bearer 凭证。升级前签发的凭证须先刷新或重新登录。
        """)]
    public async Task<IActionResult> RequestAuthAsync(
        [FromQuery(Name = "provider")] OAuthProviderKind kind,
        [FromQuery(Name = "device_id")][Required] string deviceId,
        [FromQuery(Name = "device_name")][Required(AllowEmptyStrings = true)] string deviceName,
        [FromQuery(Name = "device_os")][Required(AllowEmptyStrings = true)] string deviceOs,
        [FromQuery(Name = "callback")][Required] string callbackUri,
        [FromQuery(Name = "register")] bool register = false)
    {
        if (kind is not OAuthProviderKind.Github)
        {
            return BadRequest("不支持该登录提供方 | Unsupported sign-in provider");
        }

        if (register)
        {
            return BadRequest("请先验证邮箱，再使用 POST /OAuth/Register | Verify your email and use POST /OAuth/Register");
        }

        bool signedIn = this.TryGetUserId(out int userId);
        string? credentialVersion = null;
        if (signedIn)
        {
            var passportService = serviceProvider.GetRequiredService<PassportService>();
            credentialVersion = User.FindFirst(PassportClaimTypes.CredentialVersion)?.Value;
            if (credentialVersion is null ||
                !string.Equals(credentialVersion, await passportService.GetCredentialVersionAsync(userId).ConfigureAwait(false), StringComparison.Ordinal))
            {
                return Unauthorized("请重新登录胡桃通行证再绑定 GitHub | Sign in to Snap Hutao Passport again before linking GitHub");
            }
        }

        DeviceInfo deviceInfo = new(deviceId, deviceName, deviceOs);
        return await StartAuthorizationAsync(kind, deviceInfo, callbackUri, signedIn ? userId : -1, credentialVersion)
            .ConfigureAwait(false);
    }

    [HttpPost("Register")]
    [SwaggerOperation(Summary = "验证胡桃邮箱并开始 GitHub 注册", Description = """
        先使用 POST /Passport/v2/Verify 申请普通注册验证码。
        提供 Email、VerifyCode、DeviceId 和 Callback。可提供 DeviceName 和 DeviceOs。
        使用 HTTP 环回 IP 回调，并在浏览器打开响应 Location 中的 GitHub 授权地址。GitHub 已验证主邮箱必须与提交的邮箱一致。
        """)]
    public async Task<IActionResult> RequestRegistrationAsync([FromBody] GithubRegistrationRequest request)
    {
        HttpContext.Response.Headers.CacheControl = "no-store";
        if (!appOptions.Github.RegistrationEnabled || this.TryGetUserId(out _) ||
            GetRegistrationCallback(request.Callback) is not { } callbackUri)
        {
            return BadRequest("无法开始 GitHub 注册 | GitHub registration is not available for this request");
        }

        string normalizedEmail = request.Email.ToUpperInvariant();
        var verification = serviceProvider.GetRequiredService<IPassportRegistrationVerification>();
        if (!await verification.TryConsumeRegistrationCodeAsync(normalizedEmail, request.VerifyCode).ConfigureAwait(false))
        {
            return BadRequest("胡桃注册验证码无效或已过期 | The Snap Hutao registration code is invalid or expired");
        }

        return await StartAuthorizationAsync(OAuthProviderKind.Github, new(request.DeviceId, request.DeviceName, request.DeviceOs),
            callbackUri, registrationEmail: normalizedEmail).ConfigureAwait(false);
    }

    [Authorize]
    [HttpGet("Unbind")]
    [SwaggerOperation(Summary = "解除当前账号的第三方登录绑定", Description = "传入查询参数 provider 指定登录提供方，并使用当前账号的有效 Bearer 凭证。即使客户端未通过 UA 校验，也可解除自己的登录绑定。仅通过 GitHub 登录的账号须先通过邮箱验证设置密码。")]
    public async Task<IActionResult> UnbindAsync([FromQuery(Name = "provider")] OAuthProviderKind kind)
    {
        if (kind != OAuthProviderKind.Github)
        {
            return BadRequest("不支持该登录提供方 | Unsupported sign-in provider");
        }

        int userId = this.GetUserId();
        if (!await appDbContext.TryRemoveOAuthBindingAsync(userId, kind).ConfigureAwait(false))
        {
            return Conflict("请先通过邮箱验证设置胡桃通行证密码 | Set a Snap Hutao Passport password by email before unlinking GitHub");
        }

        return Model.Response.Response.Success("解绑成功");
    }

    [Authorize]
    [HttpGet("Status")]
    [SwaggerOperation(Summary = "查询当前账号的第三方登录绑定", Description = "传入查询参数 provider 指定登录提供方，并使用当前账号的有效 Bearer 凭证。即使客户端未通过 UA 校验，也可查询自己的绑定状态。")]
    public async Task<IActionResult> GetBindStatusAsync([FromQuery(Name = "provider")] OAuthProviderKind kind)
    {
        if (kind != OAuthProviderKind.Github)
        {
            return BadRequest("不支持该登录提供方 | Unsupported sign-in provider");
        }

        int userId = this.GetUserId();
        OAuthBindIdentity? bindIdentity = await this.appDbContext.OAuthBindIdentities
            .Where(b => b.UserId == userId && b.ProviderKind == kind)
            .SingleOrDefaultAsync()
            .ConfigureAwait(false);

        return Response<OAuthBindStatus>.Success("获取成功", bindIdentity is null ? OAuthBindStatus.NotBinded() : OAuthBindStatus.Binded(bindIdentity));
    }

    [HttpGet("Callback/Discord")]
    [SwaggerOperation(Summary = "完成 Discord 网页授权", Description = "由 Discord 携带 state、iss 及 code 或 error 返回。请使用发起授权的浏览器，并在 Discord 验证邮箱。")]
    public async Task<IActionResult> DiscordCallbackAsync([FromQuery] string? state, [FromQuery] string? code, [FromQuery] string? error, [FromQuery] string? iss)
    {
        var web = serviceProvider.GetRequiredService<WebPortalSignIn>();
        if (iss != DiscordOAuthService.Issuer || Request.Query["iss"].Count != 1 || Request.Query["state"].Count != 1 || Request.Query["code"].Count > 1
            || Request.Query["error"].Count > 1 || (Request.Query.ContainsKey("error") && Request.Query.ContainsKey("code")))
        {
            error = "invalidResponse";
        }

        return Redirect(await web.CompleteOAuthAsync(HttpContext, OAuthProviderKind.Discord, state ?? string.Empty, code, error).ConfigureAwait(false));
    }

    [HttpGet("Callback/GitHub")]
    [SwaggerOperation(Summary = "完成 GitHub 授权", Description = "由 GitHub 携带 code 和 state 跳转。授权过期或中断时，请重新发起 GitHub 登录。")]
    public async Task<IActionResult> BindGitHubCallbackAsync(
        [FromQuery(Name = "code")] string? code,
        [FromQuery(Name = "state")] string? state,
        [FromQuery(Name = "error")] string? error = null)
    {
        HttpContext.Response.Headers.CacheControl = "no-store";
        HttpContext.Response.Headers["Referrer-Policy"] = "no-referrer";

        if (WebPortalSignIn.IsGithubWebState(state))
        {
            WebPortalSignIn web = serviceProvider.GetRequiredService<WebPortalSignIn>();
            return Redirect(await web.CompleteOAuthAsync(HttpContext, OAuthProviderKind.Github, state!, code, error).ConfigureAwait(false));
        }

        if (string.IsNullOrEmpty(code) || string.IsNullOrEmpty(state))
        {
            if (string.IsNullOrEmpty(code))
            {
                ModelState.AddModelError("code", "The code field is required.");
            }

            if (string.IsNullOrEmpty(state))
            {
                ModelState.AddModelError("state", "The state field is required.");
            }

            return serviceProvider.GetRequiredService<IOptions<ApiBehaviorOptions>>().Value.InvalidModelStateResponseFactory(ControllerContext);
        }

        OAuthBindState? decryptedState = UnprotectState(state);
        if (decryptedState is null || decryptedState.ExpiresAt <= DateTimeOffset.UtcNow.ToUnixTimeSeconds() ||
            (decryptedState.Register && (!appOptions.Github.RegistrationEnabled || string.IsNullOrEmpty(decryptedState.RegistrationEmail) ||
                GetRegistrationCallback(decryptedState.CallbackUri) is null)))
        {
            return BadRequest("授权已失效，请重新发起 GitHub 登录 | Authorization expired or invalid. Start a new GitHub sign-in.");
        }

        GithubService githubService = this.serviceProvider.GetRequiredService<GithubService>();
        OAuthResult result = await githubService.HandleOAuthCallbackAsync(code, decryptedState).ConfigureAwait(false);
        if (!result.IsSuccess)
        {
            return BadRequest(result.Error);
        }

        if (result.IsBind)
        {
            return Redirect(decryptedState.CallbackUri);
        }

        ArgumentNullException.ThrowIfNull(result.TokenResponse);
        return Redirect(QueryHelpers.AddQueryString(decryptedState.CallbackUri, new Dictionary<string, string?>
        {
            ["access_token"] = result.TokenResponse.AccessToken,
            ["refresh_token"] = result.TokenResponse.RefreshToken,
            ["expires_in"] = result.TokenResponse.ExpiresIn.ToString(CultureInfo.InvariantCulture),
        }));
    }

    private static string? GetRegistrationCallback(string callback)
    {
        if (Uri.TryCreate(callback, UriKind.Absolute, out Uri? uri) &&
            uri.Scheme == Uri.UriSchemeHttp &&
            uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 &&
            uri.IsLoopback && uri.UserInfo.Length == 0 && uri.Fragment.Length == 0)
        {
            return uri.AbsoluteUri;
        }

        return null;
    }

    private async Task<IActionResult> StartAuthorizationAsync(
        OAuthProviderKind kind,
        DeviceInfo deviceInfo,
        string callbackUri,
        int userId = -1,
        string? credentialVersion = null,
        string? registrationEmail = null)
    {
        string codeVerifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        OAuthBindState state = new()
        {
            UserId = userId,
            CredentialVersion = credentialVersion,
            DeviceInfo = deviceInfo,
            CallbackUri = callbackUri,
            CodeVerifier = codeVerifier,
            ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(10).ToUnixTimeSeconds(),
            Register = registrationEmail is not null,
            RegistrationEmail = registrationEmail,
        };

        string codeChallenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(codeVerifier)));
        IOAuthProvider provider = this.serviceProvider.GetRequiredKeyedService<IOAuthProvider>(kind);
        HttpContext.Response.Headers.CacheControl = "no-store";
        return Redirect(await provider.RequestAuthUrlAsync(ProtectState(state), codeChallenge, state.Register).ConfigureAwait(false));
    }

    private string ProtectState(OAuthBindState state)
    {
        byte[] plaintext = JsonSerializer.SerializeToUtf8Bytes(state);
        byte[] payload = new byte[StateNonceLength + StateTagLength + plaintext.Length];
        Span<byte> nonce = payload.AsSpan(0, StateNonceLength);
        Span<byte> tag = payload.AsSpan(StateNonceLength, StateTagLength);
        RandomNumberGenerator.Fill(nonce);

        using AesGcm aes = new(appOptions.OAuthStateEncryptKey, StateTagLength);
        aes.Encrypt(nonce, plaintext, payload.AsSpan(StateNonceLength + StateTagLength), tag);
        return WebEncoders.Base64UrlEncode(payload);
    }

    private OAuthBindState? UnprotectState(string state)
    {
        try
        {
            byte[] payload = WebEncoders.Base64UrlDecode(state);
            if (payload.Length <= StateNonceLength + StateTagLength)
            {
                return null;
            }

            byte[] plaintext = new byte[payload.Length - StateNonceLength - StateTagLength];
            using AesGcm aes = new(appOptions.OAuthStateEncryptKey, StateTagLength);
            aes.Decrypt(payload.AsSpan(0, StateNonceLength), payload.AsSpan(StateNonceLength + StateTagLength),
                payload.AsSpan(StateNonceLength, StateTagLength), plaintext);
            return JsonSerializer.Deserialize<OAuthBindState>(plaintext);
        }
        catch (Exception exception) when (exception is FormatException or CryptographicException or JsonException)
        {
            return null;
        }
    }
}
