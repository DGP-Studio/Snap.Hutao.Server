// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class WebEmailCode
{
    [Required]
    [RegularExpression("^[a-f0-9]{32}$")]
    public string RequestId { get; init; } = default!;

    [Required]
    [RegularExpression("^[0-9]{8}$")]
    public string Code { get; init; } = default!;
}
