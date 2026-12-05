// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Service.ClientUserAgent;

namespace Snap.Hutao.Server.Controller.Filter;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ValidateClientUserAgentAttribute : Attribute, IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        ClientUserAgentService service = context.HttpContext.RequestServices.GetRequiredService<ClientUserAgentService>();
        if (await service.CheckAsync(context.HttpContext).ConfigureAwait(false) is { } rejection)
        {
            context.Result = rejection;
            return;
        }

        await next().ConfigureAwait(false);
    }
}
