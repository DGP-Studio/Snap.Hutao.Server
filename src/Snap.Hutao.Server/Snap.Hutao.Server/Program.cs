// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Disqord;
using Disqord.Bot.Hosting;
using Disqord.Gateway;
using Microsoft.AspNetCore.Hosting;
using Microsoft.OpenApi;
using Quartz;
using Quartz.AspNetCore;
using Sentry;
using Snap.Hutao.Server.Controller;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Discord;
using Snap.Hutao.Server.Job;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service;
using Snap.Hutao.Server.Service.AbyssBackup;
using Snap.Hutao.Server.Service.Afdian;
using Snap.Hutao.Server.Service.Announcement;
using Snap.Hutao.Server.Service.Authorization;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Snap.Hutao.Server.Service.DesktopAuth;
using Snap.Hutao.Server.Service.Discord;
using Snap.Hutao.Server.Service.Distribution;
using Snap.Hutao.Server.Service.Expire;
using Snap.Hutao.Server.Service.GachaLog;
using Snap.Hutao.Server.Service.GachaLog.Statistics;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Snap.Hutao.Server.Service.Github;
using Snap.Hutao.Server.Service.Legacy;
using Snap.Hutao.Server.Service.Legacy.PizzaHelper;
using Snap.Hutao.Server.Service.Licensing;
using Snap.Hutao.Server.Service.OAuth;
using Snap.Hutao.Server.Service.Ranking;
using Snap.Hutao.Server.Service.Redeem;
using Snap.Hutao.Server.Service.RoleCombat;
using Snap.Hutao.Server.Service.Sentry;
using Snap.Hutao.Server.Service.Telemetry;
using Snap.Hutao.Server.Service.Turnstile;
using Snap.Hutao.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.SwaggerUI;

namespace Snap.Hutao.Server;

public static class Program
{
    public static void Main(string[] args)
    {
        WebApplicationBuilder appBuilder = WebApplication.CreateBuilder(args);

        // Request-start diagnostics include OAuth callback query strings.
        appBuilder.Logging.AddFilter("Microsoft.AspNetCore.Hosting.Diagnostics", LogLevel.Warning);

        appBuilder.WebHost.UseSentry(options =>
        {
            options.Release = $"{DateTimeOffset.Now:yyyy.M.d.Hm}";
            options.Dsn = "http://7de19654a539bfdd56a798ce89e85137@host.docker.internal:9510/7";
            options.TracesSampleRate = 1D;
            options.SendDefaultPii = true;

            // Export, verification and administrator credentials must never enter error or trace payloads.
            options.SetBeforeSend(ExportTelemetry.FilterEvent);
            options.SetBeforeSendTransaction(ExportTelemetry.FilterTransaction);
        });

        appBuilder.Services.AddSentryTunneling();

        IServiceCollection services = appBuilder.Services;

        AppOptions appOptions = appBuilder.Configuration.GetSection("App").Get<AppOptions>()!;

        // Services
        services
            .AddAuthorization()
            .AddCors(options => options.AddDefaultPolicy(builder => builder.AllowAnyMethod().AllowAnyHeader().AllowAnyOrigin()))
            .AddDbContextPool<AppDbContext>(options =>
            {
                string connectionString = appBuilder.Configuration.GetConnectionString("PrimaryMysql8")!;

                options
                    .UseMySql(connectionString, ServerVersion.AutoDetect(connectionString))
                    .ConfigureWarnings(c => c.Log((RelationalEventId.CommandExecuted, LogLevel.Debug)));
            })
            .AddDbContextPool<MetadataDbContext>(options =>
            {
                string connectionString = appBuilder.Configuration.GetConnectionString("MetadataMysql8")!;

                options
                    .UseMySql(connectionString, ServerVersion.AutoDetect(connectionString))
                    .ConfigureWarnings(c => c.Log((RelationalEventId.CommandExecuted, LogLevel.Debug)));
            })
            .AddEndpointsApiExplorer()
            .AddHttpClient()
            .AddMemoryCache()
            .AddProblemDetails(options =>
            {
                options.CustomizeProblemDetails = context =>
                {
                    context.ProblemDetails.Extensions["retcode"] = context.ProblemDetails.Status ?? (int)ReturnCode.InternalStateException;
                    context.ProblemDetails.Extensions["message"] = context.Exception?.Message ?? string.Empty;
                };
            })
            .AddQuartz(config =>
            {
                config.ScheduleJob<GachaLogStatisticsRefreshJob>(t => t.StartNow().WithCronSchedule("0 30 */1 * * ?"));
                config.ScheduleJob<DesktopAuthorizationCleanupJob>(t => t.WithCronSchedule("0 25 3 * * ?"));
                config.ScheduleJob<LegacyStatisticsRefreshJob>(t => t.StartNow().WithCronSchedule("0 5 */1 * * ?"));
                config.ScheduleJob<SpiralAbyssRecordCleanJob>(t => t.StartNow().WithCronSchedule("0 0 4 16 * ?"));
                config.ScheduleJob<RoleCombatStatisticsRefreshJob>(t => t.StartNow().WithCronSchedule("0 10 */1 * * ?"));
                config.ScheduleJob<RoleCombatRecordCleanJob>(t => t.StartNow().WithCronSchedule("0 0 4 1 * ?"));
            })
            .AddQuartzHostedService(options => options.WaitForJobsToComplete = true)
            .AddResponseCompression()
            .AddScoped<AbyssBackupService>()
            .AddScoped<AccessionService>()
            .AddScoped<AnnouncementService>()
            .AddScoped<DistributionService>()
            .AddScoped<GachaLogService>()
            .AddScoped<GachaWebExportService>()
            .AddScoped<GithubService>()
            .AddKeyedScoped<IOAuthProvider, GithubService>(OAuthProviderKind.Github)
            .AddScoped<PassportService>()
            .AddScoped<PassportVerificationService>()
            .AddScoped<IPassportRegistrationVerification, PassportVerificationService>()
            .AddScoped<PizzaHelperRecordService>()
            .AddScoped<RecordService>()
            .AddScoped<SpiralAbyssStatisticsService>()
            .AddScoped<TelemetryService>()
            .AddScoped<RedeemService>()
            .AddSingleton<AfdianWebhookService>()
            .AddSingleton<CdnExpireService>()
            .AddSingleton<DiscordService>()
            .AddSingleton<GachaLogExpireService>()
            .AddSingleton<IAuthorizationMiddlewareResultHandler, ResponseAuthorizationMiddlewareResultHandler>()
            .AddSingleton<IRankService, RankService>()
            .AddSingleton<MailService>()
            .AddSingleton<IAccountRecoveryMailer>(provider => provider.GetRequiredService<MailService>())
            .AddSingleton<IGachaExportMailer>(provider => provider.GetRequiredService<MailService>())
            .AddSingleton<IExportVerificationStore, RedisExportVerificationStore>()
            .AddSingleton<ISentryUserFactory, SentryUserFactory>()
            .AddSingleton(appOptions)
            .AddSwaggerGen(options =>
            {
                options.SwaggerDoc("SpiralAbyss", new() { Version = "1.0", Title = "深渊统计", Description = "深渊统计数据" });
                ConfigureAbyssBackupSwagger(options);
                options.SwaggerDoc("RoleCombat", new() { Version = "1.0", Title = "剧演统计", Description = "幻想真境剧诗" });
                options.SwaggerDoc("Passport", new() { Version = "1.0", Title = "胡桃通行证", Description = "胡桃通行证" });
                options.SwaggerDoc("DesktopAuthorization", new() { Version = "1.0", Title = "第三方桌面授权", Description = "网页登录、令牌续期和已授权的祈愿接口" });
                options.SwaggerDoc("GachaLog", new() { Version = "1.0", Title = "祈愿记录", Description = "账户祈愿记录管理" });
                options.SwaggerDoc("Distribution", new() { Version = "1.0", Title = "分发管理", Description = "胡桃分发管理" });
                options.SwaggerDoc("Services", new() { Version = "1.0", Title = "服务管理", Description = "维护专用管理接口，调用需要维护权限" });
                options.SwaggerDoc("Redeem", new() { Version = "1.0", Title = "兑换码", Description = "兑换码相关接口" });
                options.SwaggerDoc("OAuth", new() { Version = "1.0", Title = "OAuth", Description = "OAuth相关接口" });
                options.SwaggerDoc("ClientUserAgentAdmin", new() { Version = "1.0", Title = "UA 管理", Description = "维护者会话专用的桌面客户端允许名单管理接口" });

                // 添加JWT Bearer认证支持
                options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    Description = "Authorization header using the Bearer scheme. Example: \"Authorization: Bearer {token}\"",
                    Name = "Authorization",
                    In = ParameterLocation.Header,
                    Type = SecuritySchemeType.ApiKey,
                    Scheme = "Bearer",
                });

                options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
                {
                    {
                        new OpenApiSecuritySchemeReference("Bearer", document),
                        []
                    },
                });

                options.IncludeXmlComments(Path.Combine(AppContext.BaseDirectory, "Snap.Hutao.Server.xml"));
                options.EnableAnnotations();
                options.OperationFilter<ClientUserAgentAdminDocumentationFilter>();
                options.OperationFilter<WebExportDocumentationFilter>();
            })
            .AddTransient<GachaLogStatisticsRefreshJob>()
            .AddTransient<GachaLogStatisticsService>()
            .AddTransient<GithubApiService>()
            .AddTransient<LegacyStatisticsRefreshJob>()
            .AddTransient<StatisticsService>()
            .AddTransient<RoleCombatRecordCleanJob>()
            .AddTransient<RoleCombatService>()
            .AddTransient<RoleCombatStatisticsRefreshJob>()
            .AddTransient<SpiralAbyssRecordCleanJob>()
            .AddTransient<ValidateCdnPermission>()
            .AddTransient<ValidateGachaLogPermission>()
            .AddTransient<WebExportFilter>()
            .AddTransient<ValidateMaintainPermission>();

        services.AddScoped<TurnstileSettingsService>();
        services.AddHttpClient<TurnstileService>();

        // Authentication
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
            {
                options.Events.OnMessageReceived = context =>
                {
                    string header = context.Request.Headers.Authorization.ToString();
                    if (context.Request.Path.StartsWithSegments(DesktopProtocol.ApiPath, StringComparison.OrdinalIgnoreCase)
                        || header.StartsWith("Bearer " + DesktopProtocol.AccessPrefix, StringComparison.OrdinalIgnoreCase)
                        || header.StartsWith("Bearer " + DesktopProtocol.RefreshPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        context.NoResult();
                    }

                    return Task.CompletedTask;
                };
                options.TokenValidationParameters = new()
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = appOptions.GetJwtSecurityKey(),
                    ValidateIssuer = true,
                    ValidIssuer = "homa.snapgenshin.com",
                    ValidateAudience = false,
                    RequireExpirationTime = true,
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(10),
                };
            });

        services.AddClientUserAgentManagement(appOptions.ClientUserAgentAdmin);
        services.AddWebPortal();
        DesktopResourcesController.ConfigureExportLimits(services);
        services.AddScoped<DesktopTokenService>();
        services.AddScoped<DesktopApplicationService>();
        services.AddSingleton<DesktopFlowStore>();
        services.AddScoped<AccountManagementService>();
        services.AddScoped<BenefitGrantService>();
        services.AddScoped<AccountEmailRecoveryService>();
        services.AddScoped<WebAccountProfileService>();
        services.AddSingleton<WebAccountCodeStore>();
        services.AddSingleton<IWebAccountCodeMailer>(provider => provider.GetRequiredService<MailService>());
        services.AddSingleton<WebAccountCodeDelivery>();
        services.AddHostedService(provider => provider.GetRequiredService<WebAccountCodeDelivery>());
        services.ConfigureWebPortalHosting(appOptions);

        // Identity
        services
            .AddIdentityCore<HutaoUser>(options =>
            {
                PasswordOptions passwordOptions = options.Password;

                passwordOptions.RequiredLength = 8;
                passwordOptions.RequiredUniqueChars = 0;
                passwordOptions.RequireLowercase = false;
                passwordOptions.RequireUppercase = false;
                passwordOptions.RequireNonAlphanumeric = false;
                passwordOptions.RequireDigit = false;
            })
            .AddEntityFrameworkStores<AppDbContext>();

        // Mvc
        services
            .AddControllers(options =>
            {
                // Disable non-nullable as [Required]
                options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true;
            })
            .AddJsonOptions(options =>
            {
                JsonSerializerOptions jsonOptions = options.JsonSerializerOptions;

                jsonOptions.PropertyNamingPolicy = null;
                jsonOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
                jsonOptions.Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;
                jsonOptions.PropertyNameCaseInsensitive = true;
                jsonOptions.WriteIndented = true;
            });

        // Discord Bot
        appBuilder.Host.ConfigureDiscordBot<HutaoServerBot>((hostContext, botContext) =>
        {
            botContext.OwnerIds = appOptions.Discord.OwnerIds.Select(id => (Snowflake)id);
            botContext.Intents = GatewayIntents.LibraryRecommended | GatewayIntents.DirectMessages;
            botContext.Token = appOptions.Discord.Token;
        });

        WebApplication app = appBuilder.Build();
        MigrateDatabase(app);

        // 中间件的顺序敏感
        // https://learn.microsoft.com/zh-cn/aspnet/core/fundamentals/middleware/#middleware-order
        // ExceptionHandler
        app.UseExceptionHandler();

        UsePrivateResponseHeaders(app);

        // HSTS
        // HttpsRedirection
        app.UseForwardedHeaders();
        app.UseHttpsRedirection();
        app.UseWebPortalProtection();
        app.UseWebPortalRedirects();

        // Static Files
        app.UseDefaultFiles(new DefaultFilesOptions()
        {
            DefaultFileNames =
            {
                "index.html",
            },
        });
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                context.Context.Response.Headers.XFrameOptions = "DENY";
            },
        });

        // Routes
        // CORS
        app.UseCors();
        app.UseRateLimiter();

        // Authentication
        app.UseAuthentication();

        // Authorization
        app.UseAuthorization();

        // Custom
        app.UseResponseCompression();

        app.UseSwagger();
        app.UseSwaggerUI(option =>
        {
            option.RoutePrefix = "doc";
            option.DocumentTitle = "Hutao API Documentation";
            option.InjectStylesheet("/css/style.css");
            option.HeadContent += """<link rel="icon" href="/favicon.ico?v=kirara" sizes="16x16 32x32 48x48 64x64 128x128 256x256">""";

            option.SwaggerEndpoint("/swagger/SpiralAbyss/swagger.json", "深渊统计");
            option.SwaggerEndpoint("/swagger/AbyssBackup/swagger.json", "深渊记录云备份");
            option.SwaggerEndpoint("/swagger/RoleCombat/swagger.json", "剧演统计");
            option.SwaggerEndpoint("/swagger/Passport/swagger.json", "胡桃通行证");
            option.SwaggerEndpoint("/swagger/DesktopAuthorization/swagger.json", "第三方桌面授权");
            option.SwaggerEndpoint("/swagger/GachaLog/swagger.json", "祈愿记录");
            option.SwaggerEndpoint("/swagger/Distribution/swagger.json", "分发管理");
            option.SwaggerEndpoint("/swagger/Redeem/swagger.json", "兑换码");
            option.SwaggerEndpoint("/swagger/OAuth/swagger.json", "OAuth");
            option.SwaggerEndpoint("/swagger/Services/swagger.json", "服务管理");
            option.SwaggerEndpoint("/swagger/ClientUserAgentAdmin/swagger.json", "UA 管理");

            option.DefaultModelExpandDepth(-1);
            option.DocExpansion(DocExpansion.None);
        });

        // Endpoint
        app.MapControllers();
        app.Run();
    }

    internal static void ConfigureAbyssBackupSwagger(Swashbuckle.AspNetCore.SwaggerGen.SwaggerGenOptions options)
    {
        const string Group = "AbyssBackup";
        options.SwaggerDoc(Group, new() { Version = "1.0", Title = "深渊记录云备份", Description = "个人深境螺旋、幻想真境剧诗和幽境危战档案" });

        // Keep legacy ungrouped actions in their existing documents only.
        options.DocInclusionPredicate(static (document, api) => api.GroupName == document || (api.GroupName is null && document != Group));
    }

    internal static void UsePrivateResponseHeaders(WebApplication app)
    {
        // Also cover validation/body-limit errors before controller action filters execute.
        app.Use(async (context, next) =>
        {
            PathString path = context.Request.Path;
            if (path.StartsWithSegments("/GachaLog/WebExport", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/AbyssBackup", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/GachaLog/Entries", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments("/GachaLog/Retrieve", StringComparison.OrdinalIgnoreCase)
                || path.StartsWithSegments(ClientUserAgentAdminAuthentication.ApiPath, StringComparison.OrdinalIgnoreCase))
            {
                context.Response.OnStarting(() =>
                {
                    context.Response.Headers.CacheControl = "no-store";
                    context.Response.Headers.Pragma = "no-cache";
                    return Task.CompletedTask;
                });
            }

            await next(context).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// 迁移数据库
    /// </summary>
    /// <param name="app">app</param>
    [Conditional("RELEASE")]
    private static void MigrateDatabase(IHost app)
    {
        using (IServiceScope scope = app.Services.CreateScope())
        {
            AppDbContext context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (context.Database.IsRelational() && context.Database.GetPendingMigrations().Any())
            {
                context.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
                context.Database.Migrate();
            }
        }
    }
}
