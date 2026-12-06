// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.ClientUserAgent;

public sealed record ClientUserAgentAdminLogin
{
    [Required]
    [StringLength(256)]
    public string UserName { get; init; } = string.Empty;

    [Required]
    [StringLength(1024)]
    public string Password { get; init; } = string.Empty;

    [StringLength(2048)]
    public string? TurnstileToken { get; init; }
}
