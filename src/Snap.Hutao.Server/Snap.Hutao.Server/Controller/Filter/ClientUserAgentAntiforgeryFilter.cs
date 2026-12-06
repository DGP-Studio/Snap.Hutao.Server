// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Antiforgery;

namespace Snap.Hutao.Server.Controller.Filter;

public sealed class ClientUserAgentAntiforgeryFilter : IAsyncAuthorizationFilter
{
    private readonly IAntiforgery antiforgery;

    public ClientUserAgentAntiforgeryFilter(IAntiforgery antiforgery)
    {
        this.antiforgery = antiforgery;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        string method = context.HttpContext.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method)
            && !await antiforgery.IsRequestValidAsync(context.HttpContext).ConfigureAwait(false))
        {
            context.Result = new BadRequestObjectResult(new { error = "csrf", message = "表单令牌无效，请刷新页面后重试。" });
        }
    }
}
