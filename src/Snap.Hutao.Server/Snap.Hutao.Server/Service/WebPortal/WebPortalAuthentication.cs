// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.Discord;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.WebPortal;

public static class WebPortalAuthentication
{
    public const string Scheme = "HutaoWeb";
    public const string MaintainerPolicy = "HutaoWebMaintainer";
    public const string MaintainerRole = "Maintainer";
    public const string ApiPath = "/api/web";
    public const string SessionCookie = "__Host-HutaoWeb";
    public const string AntiforgeryCookie = "__Host-HutaoWebCsrf";
    public const string AntiforgeryHeader = "X-Hutao-CSRF";

    private const string StampClaim = "hutao:web:stamp";
    private const string UserNameClaim = "hutao:web:username";
    private const string TicketClaim = "hutao:web:ticket";
    private static readonly TimeSpan SessionLifetime = TimeSpan.FromHours(8);

    public static IServiceCollection AddWebPortal(this IServiceCollection services)
    {
        services.AddSingleton<RedisWebPortalStore>();
        services.AddSingleton<IWebPortalStore>(provider => provider.GetRequiredService<RedisWebPortalStore>());
        services.AddScoped<WebPortalSignIn>();
        services.AddScoped<WebOAuthAccounts>();
        services.AddHttpClient<DiscordOAuthService>(client =>
        {
            client.Timeout = TimeSpan.FromSeconds(15);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("DiscordBot (https://github.com/DGP-Studio/Snap.Hutao.Server, 1.0)");
        })
            .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
            .RemoveAllLoggers();
        services.AddAuthentication().AddCookie(Scheme, options =>
        {
            options.Cookie.Name = SessionCookie;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.ExpireTimeSpan = SessionLifetime;
            options.SlidingExpiration = false;
            options.Events.OnValidatePrincipal = ValidatePrincipalAsync;
            options.Events.OnRedirectToLogin = context =>
            {
                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                return Task.CompletedTask;
            };
            options.Events.OnRedirectToAccessDenied = context =>
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                return Task.CompletedTask;
            };
        });
        services.AddAuthorizationBuilder().AddPolicy(MaintainerPolicy, policy => policy
            .AddAuthenticationSchemes(Scheme)
            .RequireAuthenticatedUser()
            .RequireRole(MaintainerRole));

        services.AddAntiforgery(options =>
        {
            options.HeaderName = AntiforgeryHeader;
            options.Cookie.Name = AntiforgeryCookie;
            options.Cookie.Path = "/";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        });
        return services;
    }

    public static void ConfigureWebPortalHosting(this IServiceCollection services, AppOptions options)
    {
        if (!string.IsNullOrWhiteSpace(options.WebPortal.DataProtectionKeyPath))
        {
            services.AddDataProtection()
                .SetApplicationName("Snap.Hutao.Server")
                .PersistKeysToFileSystem(new DirectoryInfo(options.WebPortal.DataProtectionKeyPath));
        }

        services.Configure<ForwardedHeadersOptions>(headers =>
        {
            headers.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
            headers.ForwardLimit = 1;
            headers.KnownProxies.Clear();
            headers.KnownIPNetworks.Clear();
            foreach (string entry in options.WebPortal.TrustedProxies)
            {
                if (IPAddress.TryParse(entry, out IPAddress? address))
                {
                    headers.KnownProxies.Add(address);
                }
                else if (System.Net.IPNetwork.TryParse(entry, out System.Net.IPNetwork network))
                {
                    headers.KnownIPNetworks.Add(network);
                }
                else
                {
                    throw new InvalidOperationException("Invalid web portal trusted proxy address or CIDR.");
                }
            }

            if (options.WebPortal.TrustedProxies.Length == 0)
            {
                headers.ForwardedHeaders = ForwardedHeaders.None;
            }
        });
    }

    public static IApplicationBuilder UseWebPortalProtection(this IApplicationBuilder app)
    {
        return app.Use(async (context, next) =>
        {
            PathString path = context.Request.Path;
            if (!path.StartsWithSegments(ApiPath, StringComparison.OrdinalIgnoreCase)
                && !path.StartsWithSegments(DesktopProtocol.ApiPath, StringComparison.OrdinalIgnoreCase)
                && !path.Equals(DesktopProtocol.PagePath, StringComparison.OrdinalIgnoreCase)
                && !path.StartsWithSegments(ClientUserAgentAdminAuthentication.ApiPath, StringComparison.OrdinalIgnoreCase)
                && !path.StartsWithSegments("/OAuth/Callback/Discord", StringComparison.OrdinalIgnoreCase)
                && !(path.Equals("/OAuth/Callback/GitHub", StringComparison.OrdinalIgnoreCase)
                    && WebPortalSignIn.IsGithubWebState(context.Request.Query["state"])))
            {
                await next(context).ConfigureAwait(false);
                return;
            }

            context.Response.Headers.CacheControl = "no-store";
            context.Response.Headers.Pragma = "no-cache";
            context.Response.Headers["Referrer-Policy"] = "no-referrer";
            if (!context.Request.IsHttps)
            {
                context.Response.StatusCode = StatusCodes.Status400BadRequest;
                return;
            }

            try
            {
                await next(context).ConfigureAwait(false);
            }
            catch (Exception exception) when (!context.Response.HasStarted
                && exception is not OperationCanceledException)
            {
                ILogger logger = context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger(Scheme);
                logger.LogWarning("Web portal request failed ({ExceptionType})", exception.GetType().Name);
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                await context.Response.WriteAsJsonAsync(new { error = "unavailable" }).ConfigureAwait(false);
            }
        });
    }

    public static async Task SignInAsync(HttpContext context, HutaoUser user)
    {
        await RevokeAsync(context).ConfigureAwait(false);
        AuthenticationProperties properties = new() { ExpiresUtc = DateTimeOffset.UtcNow.Add(SessionLifetime) };
        IWebPortalStore store = context.RequestServices.GetRequiredService<IWebPortalStore>();
        string key = await store.StoreAsync(new(CreatePrincipal(user), properties, Scheme)).ConfigureAwait(false);
        ClaimsPrincipal cookie = new(new ClaimsIdentity([new(TicketClaim, key)], Scheme));
        await context.SignInAsync(Scheme, cookie, properties).ConfigureAwait(false);
    }

    public static async Task SignOutAsync(HttpContext context)
    {
        await RevokeAsync(context).ConfigureAwait(false);
        await context.SignOutAsync(Scheme).ConfigureAwait(false);
    }

    public static HutaoUser CurrentUser(HttpContext context)
    {
        return (HutaoUser)context.Items[typeof(WebPortalAuthentication)]!;
    }

    internal static string? GetSessionBinding(ClaimsPrincipal? principal)
    {
        return principal?.FindFirstValue(TicketClaim) is { } key
            ? Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key)))
            : null;
    }

    private static ClaimsPrincipal CreatePrincipal(HutaoUser user, string? key = null)
    {
        List<Claim> claims =
        [
            new(ClaimTypes.NameIdentifier, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(StampClaim, user.SecurityStamp ?? string.Empty),
            new(UserNameClaim, user.NormalizedUserName ?? string.Empty),
        ];
        if (user.IsMaintainer)
        {
            claims.Add(new(ClaimTypes.Role, MaintainerRole));
        }

        if (key is not null)
        {
            claims.Add(new(TicketClaim, key));
        }

        return new(new ClaimsIdentity(claims, Scheme));
    }

    private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        UserManager<HutaoUser> users = context.HttpContext.RequestServices.GetRequiredService<UserManager<HutaoUser>>();
        IWebPortalStore store = context.HttpContext.RequestServices.GetRequiredService<IWebPortalStore>();
        string? key = context.Principal?.FindFirstValue(TicketClaim);
        if (key is null
            || await store.RetrieveAsync(key).ConfigureAwait(false) is not { } stored
            || stored.Properties.ExpiresUtc is not { } expiry || expiry <= DateTimeOffset.UtcNow
            || stored.Principal is not { } principal
            || await users.GetUserAsync(principal).ConfigureAwait(false) is not { } user
            || !string.Equals(user.SecurityStamp ?? string.Empty, principal.FindFirstValue(StampClaim), StringComparison.Ordinal)
            || !string.Equals(user.NormalizedUserName ?? string.Empty, principal.FindFirstValue(UserNameClaim), StringComparison.Ordinal))
        {
            context.RejectPrincipal();
            if (key is not null)
            {
                await store.RemoveAsync(key).ConfigureAwait(false);
            }

            return;
        }

        context.HttpContext.Items[typeof(WebPortalAuthentication)] = user;
        context.ReplacePrincipal(CreatePrincipal(user, key));
    }

    private static async Task RevokeAsync(HttpContext context)
    {
        AuthenticateResult current = await context.AuthenticateAsync(Scheme).ConfigureAwait(false);
        if (current.Principal?.FindFirstValue(TicketClaim) is { } key)
        {
            await context.RequestServices.GetRequiredService<IWebPortalStore>().RemoveAsync(key).ConfigureAwait(false);
        }
    }
}
