// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.OpenApi;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Snap.Hutao.Server.Controller.Filter;

public sealed class ClientUserAgentAdminDocumentationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.ApiDescription.ActionDescriptor is not ControllerActionDescriptor action
            || action.ControllerTypeInfo.AsType() != typeof(ClientUserAgentAdminController))
        {
            return;
        }

        // Use the same-origin administrator session instead of the global Passport Bearer requirement.
        operation.Security = [];
        if (context.ApiDescription.HttpMethod is "GET" or "HEAD")
        {
            return;
        }

        operation.Parameters ??= [];
        operation.Parameters.Add(new OpenApiParameter
        {
            Name = ClientUserAgentAdminAuthentication.AntiforgeryHeader,
            In = ParameterLocation.Header,
            Required = true,
            Description = "同一后台会话获取的表单令牌。",
            Schema = new OpenApiSchema { Type = JsonSchemaType.String },
        });
    }
}
