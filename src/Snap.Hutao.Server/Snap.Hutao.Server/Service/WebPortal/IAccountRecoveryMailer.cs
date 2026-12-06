// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Service.WebPortal;

public interface IAccountRecoveryMailer
{
    Task SendEmailRecoveryAsync(string address, string confirmationUrl, string code);

    Task SendEmailChangedNoticeAsync(string address);
}
