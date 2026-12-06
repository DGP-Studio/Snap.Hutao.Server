// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Passport;

namespace Snap.Hutao.Server.Service.OAuth;

public sealed class OAuthBindState
{
    public int UserId { get; init; } = -1;

    public string? CredentialVersion { get; init; }

    public required DeviceInfo DeviceInfo { get; init; }

    public required string CallbackUri { get; init; }

    public required string CodeVerifier { get; init; }

    public required long ExpiresAt { get; init; }

    public bool Register { get; init; }

    public string? RegistrationEmail { get; init; }
}
