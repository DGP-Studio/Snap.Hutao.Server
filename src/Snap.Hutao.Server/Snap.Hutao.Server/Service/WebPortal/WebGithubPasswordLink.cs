// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Entity.Passport;

namespace Snap.Hutao.Server.Service.WebPortal;

public sealed class WebGithubPasswordLink
{
    public required string RequestId { get; init; }

    public required string Email { get; init; }

    public required string CredentialVersion { get; init; }

    public required OAuthBindIdentity Identity { get; init; }
}
