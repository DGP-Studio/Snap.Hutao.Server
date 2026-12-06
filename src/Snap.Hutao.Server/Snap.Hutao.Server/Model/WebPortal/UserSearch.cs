// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.WebPortal;

public sealed class UserSearch
{
    [Range(1, int.MaxValue)]
    public int? UserId { get; set; }

    [MaxLength(256)]
    public string? Email { get; set; }

    public bool? Maintainer { get; set; }

    public bool? Developer { get; set; }

    public bool? GachaActive { get; set; }

    public bool? CdnActive { get; set; }

    [Range(1, 10000000)]
    public int Page { get; set; } = 1;
}
