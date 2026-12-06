// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Authentication.Cookies;
using Snap.Hutao.Server.Core;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Option;
using System.Security.Claims;
using System.Threading.RateLimiting;

namespace Snap.Hutao.Server.Service.ClientUserAgent;

public static class ClientUserAgentAdminAuthentication
{
    public const string Scheme = "HutaoUserAgentAdmin";
    public const string ApiPath = "/admin/user-agent/api";
    public const string AntiforgeryHeader = "X-Hutao-CSRF";
    public const string LoginRateLimit = "HutaoUserAgentAdminLogin";
    public const string SecurityStampClaim = "hutao:admin:security_stamp";

    public static IServiceCollection AddClientUserAgentManagement(this IServiceCollection services, ClientUserAgentAdminOptions adminOptions)
    {
        services.AddScoped<ClientUserAgentService>();
        services.AddAuthentication().AddCookie(Scheme, options =>
        {
            options.Cookie.Name = "__Secure-HutaoUserAgentAdmin";
            options.Cookie.Path = ApiPath;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(30);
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

        services.AddAntiforgery(options =>
        {
            options.HeaderName = AntiforgeryHeader;
            options.Cookie.Name = "__Secure-HutaoUserAgentCsrf";
            options.Cookie.Path = ApiPath;
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Strict;
            options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
        });

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(LoginRateLimit, context => RateLimitPartition.GetFixedWindowLimiter(
                ClientIpAddress.Resolve(context, adminOptions.TrustedProxies),
                _ => new FixedWindowRateLimiterOptions { PermitLimit = 15, Window = TimeSpan.FromMinutes(1) }));
        });

        return services;
    }

    private static async Task ValidatePrincipalAsync(CookieValidatePrincipalContext context)
    {
        UserManager<HutaoUser> users = context.HttpContext.RequestServices.GetRequiredService<UserManager<HutaoUser>>();
        if (context.Principal is not { } principal
            || await users.GetUserAsync(principal).ConfigureAwait(false) is not { IsMaintainer: true } user
            || !string.Equals(await users.GetSecurityStampAsync(user).ConfigureAwait(false), principal.FindFirstValue(SecurityStampClaim), StringComparison.Ordinal))
        {
            context.RejectPrincipal();
        }
    }
}
