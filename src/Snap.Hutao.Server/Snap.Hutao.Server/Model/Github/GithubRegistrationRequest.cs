// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Github;

public sealed class GithubRegistrationRequest
{
    [Required]
    [EmailAddress]
    [StringLength(256)]
    public string Email { get; init; } = default!;

    [Required]
    [RegularExpression("[A-Za-z0-9]{8}")]
    public string VerifyCode { get; init; } = default!;

    [Required]
    public string DeviceId { get; init; } = default!;

    public string? DeviceName { get; init; }

    public string? DeviceOs { get; init; }

    [Required]
    public string Callback { get; init; } = default!;
}
