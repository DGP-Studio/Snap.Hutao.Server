// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.OpenApi;
using Snap.Hutao.Server.Service.GachaLog.WebExport;
using Swashbuckle.AspNetCore.SwaggerGen;

namespace Snap.Hutao.Server.Controller.Filter;

public sealed class WebExportDocumentationFilter : IOperationFilter
{
    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        if (context.ApiDescription.ActionDescriptor is not ControllerActionDescriptor action)
        {
            return;
        }

        if (action.ControllerTypeInfo.AsType() == typeof(TurnstileController) || action.ControllerTypeInfo.AsType() == typeof(RedeemController))
        {
            // Public configuration and anonymous redemption do not require a passport Bearer token.
            operation.Security = [];
            return;
        }

        if (action.ControllerTypeInfo.AsType() != typeof(GachaWebExportController))
        {
            return;
        }

        // This group uses an export-only header instead of the global passport Bearer requirement.
        operation.Security = [];
        if (action.ActionName is "Entries" or "Download" or "Logout")
        {
            operation.Parameters ??= [];
            operation.Parameters.Add(new OpenApiParameter
            {
                Name = ExportSecurity.TokenHeader,
                In = ParameterLocation.Header,
                Required = action.ActionName != "Logout",
                Description = "邮箱验证成功后取得的导出凭证，有效期 15 分钟。",
                Schema = new OpenApiSchema { Type = JsonSchemaType.String },
            });
        }
    }
}
