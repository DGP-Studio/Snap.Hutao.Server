// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.DesktopAuth;

namespace Snap.Hutao.Server.Service.DesktopAuth;

internal sealed class DesktopChallenge
{
    public Guid ClientId { get; init; }

    public DesktopScope Scopes { get; init; }

    public string RedirectUri { get; init; } = default!;

    public string State { get; init; } = default!;

    public string CodeChallenge { get; init; } = default!;
}
