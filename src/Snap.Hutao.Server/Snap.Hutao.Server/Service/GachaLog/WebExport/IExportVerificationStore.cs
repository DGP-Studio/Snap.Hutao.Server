// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.GachaLog.WebExport;

namespace Snap.Hutao.Server.Service.GachaLog.WebExport;

public interface IExportVerificationStore
{
    Task<int> ReserveSendAsync(string normalizedEmail, string ip, string requestId, string codeHash, ExportIdentity? identity);

    Task ActivateCodeAsync(string requestId);

    Task CancelCodeAsync(string requestId);

    Task<ExportIdentity?> ConsumeCodeAsync(string requestId, string codeHash, string ip);

    Task SaveSessionAsync(string tokenHash, ExportIdentity identity);

    Task<ExportIdentity?> GetSessionAsync(string tokenHash);

    Task DeleteSessionAsync(string tokenHash);
}
