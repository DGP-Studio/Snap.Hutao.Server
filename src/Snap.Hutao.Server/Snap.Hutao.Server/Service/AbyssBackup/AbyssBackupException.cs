// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Response;

namespace Snap.Hutao.Server.Service.AbyssBackup;

internal sealed class AbyssBackupException : Exception
{
    public AbyssBackupException(ReturnCode code)
    {
        Code = code;
    }

    public ReturnCode Code { get; }
}
