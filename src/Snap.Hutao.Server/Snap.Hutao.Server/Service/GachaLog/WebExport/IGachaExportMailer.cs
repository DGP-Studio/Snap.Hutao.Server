// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public interface IGachaExportMailer
{
    Task SendGachaExportVerifyCodeAsync(string emailAddress, string code);
}
