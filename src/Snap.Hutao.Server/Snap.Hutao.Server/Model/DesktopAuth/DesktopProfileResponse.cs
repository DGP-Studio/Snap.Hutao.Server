// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Server.Model.DesktopAuth;

internal sealed class DesktopProfileResponse
{
    [JsonPropertyName("email")]
    public required string? Email { get; init; }

    [JsonPropertyName("emailVerified")]
    public required bool EmailVerified { get; init; }

    [JsonPropertyName("githubLinked")]
    public bool GithubLinked => GithubAccount is not null;

    [JsonPropertyName("githubAccount")]
    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public required GithubProfile? GithubAccount { get; init; }

    internal sealed class GithubProfile
    {
        [JsonPropertyName("username")]
        public required string Username { get; init; }
    }
}
