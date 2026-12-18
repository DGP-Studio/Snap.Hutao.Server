// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Response;
using Snap.Hutao.Server.Service.AbyssBackup;

namespace Snap.Hutao.Server.Controller.Filter;

public sealed class AbyssBackupFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!context.TryGetUserId(out int id) || id <= 0)
        {
            context.Result = Error(ReturnCode.LoginFail);
            return;
        }

        if (!context.ModelState.IsValid)
        {
            context.Result = Error(ReturnCode.InvalidAbyssBackup);
            return;
        }

        ActionExecutedContext result = await next().ConfigureAwait(false);
        if (result.Exception is AbyssBackupException failure)
        {
            result.ExceptionHandled = true;
            result.Result = Error(failure.Code);
        }
        else if (result.Exception is not null and not OperationCanceledException)
        {
            // Database and serialization exceptions may contain backup data.
            context.HttpContext.RequestServices.GetRequiredService<ILogger<AbyssBackupFilter>>()
                .LogWarning("Abyss backup operation failed ({ExceptionType})", result.Exception.GetType().Name);
            result.ExceptionHandled = true;
            result.Result = Error(ReturnCode.AbyssBackupUnavailable);
        }
    }

    private static JsonResult Error(ReturnCode code)
    {
        (int status, string message, string key) = code switch
        {
            ReturnCode.LoginFail => (401, "请先登录胡桃通行证", ServerKeys.ServerPassportLoginRequired),
            ReturnCode.GachaLogServiceNotAllowed => (403, "未开通祈愿云服务或已到期", ServerKeys.ServerGachaLogServiceInsufficientTime),
            ReturnCode.InvalidAbyssBackup => (400, "请检查 UID、期号和战绩内容", ServerKeys.ServerAbyssBackupInvalid),
            ReturnCode.AbyssBackupMissing => (404, "未找到指定档案或期次", ServerKeys.ServerAbyssBackupMissing),
            ReturnCode.AbyssBackupConflict => (409, "备份已变更，请刷新清单后再次确认", ServerKeys.ServerAbyssBackupConflict),
            ReturnCode.TooManyAbyssUids => (409, "最多可保存 5 个 UID 的深渊备份", ServerKeys.ServerAbyssBackupSlotLimit),
            _ => (503, "深渊备份暂时不可用，请稍后重试", ServerKeys.ServerAbyssBackupUnavailable),
        };
        return new(Response.FailResponse(code, message, key)) { StatusCode = status };
    }
}
