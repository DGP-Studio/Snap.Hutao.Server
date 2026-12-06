// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Response;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public sealed class WebExportException : Exception
{
    public WebExportException(int statusCode, ReturnCode code, string message, int retryAfter = 0)
        : base(message)
    {
        StatusCode = statusCode;
        Code = code;
        RetryAfter = retryAfter;
    }

    public int StatusCode { get; }

    public ReturnCode Code { get; }

    public int RetryAfter { get; }
}
