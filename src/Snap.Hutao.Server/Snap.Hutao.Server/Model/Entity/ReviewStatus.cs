// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity;

public enum ReviewStatus
{
    Pending,
    Approved,
    Rejected,
    Revoked,

    // Older reviewers must not approve desktop registrations whose profile permission they cannot display.
    PendingProfileRegistration,
}
