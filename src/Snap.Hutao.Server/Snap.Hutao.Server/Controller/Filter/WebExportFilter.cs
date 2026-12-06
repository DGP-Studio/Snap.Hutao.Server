// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Option;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Snap.Hutao.Server.Service.Turnstile;
using System.Globalization;

namespace Snap.Hutao.Server.Controller.Filter;

public sealed class WebExportFilter : IAsyncActionFilter, IOrderedFilter
{
    private readonly AppOptions options;
    private readonly ILogger<WebExportFilter> logger;

    public WebExportFilter(AppOptions appOptions, ILogger<WebExportFilter> logger)
    {
        options = appOptions;
        this.logger = logger;
    }

    public int Order => -3000;

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        HttpResponse response = context.HttpContext.Response;
        response.Headers.CacheControl = "no-store";
        response.Headers.Pragma = "no-cache";
        if (context.ActionDescriptor.RouteValues["action"] != "Config"
            && (!options.GachaWebExport.Enabled
                || await context.HttpContext.RequestServices.GetRequiredService<TurnstileSettingsService>()
                    .ReadAsync(context.HttpContext.RequestAborted).ConfigureAwait(false) is not { CanProceed: true }))
        {
            context.Result = Error(503, ReturnCode.GachaLogServiceNotAllowed, "网页导出服务暂未开放。");
            return;
        }

        if (!context.ModelState.IsValid)
        {
            context.Result = Error(400, ReturnCode.InvalidRequestBody, "请求字段无效，请检查邮箱、验证码或所选 UID。");
            return;
        }

        ActionExecutedContext executed = await next().ConfigureAwait(false);
        if (executed.Exception is WebExportException exception)
        {
            executed.ExceptionHandled = true;
            executed.Result = Error(exception.StatusCode, exception.Code, exception.Message);
            if (exception.RetryAfter > 0)
            {
                response.Headers.RetryAfter = exception.RetryAfter.ToString(CultureInfo.InvariantCulture);
            }
        }
        else if (executed.Exception is not null)
        {
            // Dependency exceptions may contain request data; never log the exception or its message.
            logger.LogWarning("Web export dependency failed ({ExceptionType})", executed.Exception.GetType().Name);
            executed.ExceptionHandled = true;
            executed.Result = Error(503, ReturnCode.InternalStateException, "导出服务暂时不可用，请稍后重试。");
        }
    }

    private static JsonResult Error(int statusCode, ReturnCode code, string message)
    {
        return new(new Response(code, message)) { StatusCode = statusCode };
    }
}
