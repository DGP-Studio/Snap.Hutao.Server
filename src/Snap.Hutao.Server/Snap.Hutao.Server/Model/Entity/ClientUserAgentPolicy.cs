// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity;

[Table("client_user_agent_policy")]
public sealed class ClientUserAgentPolicy
{
    public const int PolicyId = 1;

    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    public bool Enabled { get; set; }

    public string RulesJson { get; set; } = "[]";

    [ConcurrencyCheck]
    public Guid Revision { get; set; }
}
