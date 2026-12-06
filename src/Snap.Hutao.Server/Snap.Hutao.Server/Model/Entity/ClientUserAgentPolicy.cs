// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.Entity;

[Table("client_user_agent_policy")]
public sealed class ClientUserAgentPolicy
{
    public const int PolicyId = 1;

    internal const string InitialBackupEndpoints = """["GET /GachaLog/Delete","GET /GachaLog/EndIds","GET /GachaLog/Entries","GET /GachaLog/LimitedRetrieve","POST /GachaLog/Retrieve","POST /GachaLog/Upload"]""";
    internal const string InitialRules = """[{"Id":"298a7384-79dc-40ab-a707-90b825101df8","ClientName":"Snap Hutao","Mode":"Any"}]""";
    internal static readonly Guid InitialRevision = new("a5c6929a-2115-4649-86d4-c2007ac03f2e");

    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; }

    public bool Enabled { get; set; }

    public string RulesJson { get; set; } = "[]";

    public string? EnabledEndpointsJson { get; set; }

    [ConcurrencyCheck]
    public Guid Revision { get; set; }
}
