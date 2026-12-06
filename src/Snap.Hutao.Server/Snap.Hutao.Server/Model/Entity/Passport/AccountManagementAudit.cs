// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.Passport;

[Table("account_management_audit")]
[Index(nameof(UserId), nameof(Id))]
public sealed class AccountManagementAudit
{
    public long Id { get; set; }

    public int UserId { get; set; }

    public int ActorId { get; set; }

    [MaxLength(32)]
    public string Action { get; set; } = default!;

    [MaxLength(500)]
    public string Reason { get; set; } = default!;

    public long CreatedAt { get; set; }
}
