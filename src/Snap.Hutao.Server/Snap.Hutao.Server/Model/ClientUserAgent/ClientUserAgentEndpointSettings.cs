// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.ClientUserAgent;

public sealed record ClientUserAgentEndpointSettings
{
    [Required]
    [StringLength(256)]
    public string EndpointId { get; init; } = string.Empty;

    [Required]
    public bool? Enabled { get; init; }

    [Required]
    public Guid? Revision { get; init; }
}
