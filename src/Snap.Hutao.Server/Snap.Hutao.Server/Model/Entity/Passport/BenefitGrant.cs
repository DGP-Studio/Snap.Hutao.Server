// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Server.Model.Entity.Redeem;

namespace Snap.Hutao.Server.Model.Entity.Passport;

[Table("benefit_grants")]
[Index(nameof(ActorId), nameof(UserId), nameof(CreatedAt))]
public sealed class BenefitGrant
{
    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public Guid Id { get; set; }

    public int ActorId { get; set; }

    public int? UserId { get; set; }

    public RedeemCodeTargetServiceType Service { get; set; }

    public int Days { get; set; }

    public long CreatedAt { get; set; }

    public int AffectedUsers { get; set; }

    public long? ExpiresAt { get; set; }
}
