// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Option;

namespace Snap.Hutao.Server.Service.Turnstile;

public sealed class TurnstilePolicy
{
    public required Guid Revision { get; init; }

    public required bool Required { get; init; }

    public required TurnstileOptions Widget { get; init; }

    public bool CanProceed => !Required || Widget.IsAvailable;
}
