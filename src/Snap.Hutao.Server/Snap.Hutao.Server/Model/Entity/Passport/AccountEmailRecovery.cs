// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity.Passport;

[Table("account_email_recovery")]
[Index(nameof(TokenHash), IsUnique = true)]
public sealed class AccountEmailRecovery
{
    [Key]
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int UserId { get; set; }

    [ForeignKey(nameof(UserId))]
    public HutaoUser User { get; set; } = default!;

    [ConcurrencyCheck]
    public Guid Revision { get; set; }

    public int ActorId { get; set; }

    [MaxLength(256)]
    public string? Address { get; set; }

    [MaxLength(256)]
    public string? OriginalName { get; set; }

    [MaxLength(128)]
    public string? SecurityStamp { get; set; }

    [MaxLength(64)]
    public string? TokenHash { get; set; }

    [MaxLength(32)]
    public string Status { get; set; } = default!;

    public long ExpiresAt { get; set; }
}
