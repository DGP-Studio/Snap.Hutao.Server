// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Service.WebPortal;

public enum AccountManagementResult
{
    Success,
    NotFound,
    Forbidden,
    Conflict,
    Invalid,
    EmailInUse,
    RateLimited,
    MailFailed,
}
