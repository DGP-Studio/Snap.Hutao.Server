// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore.Storage;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.DesktopAuth;
using Snap.Hutao.Server.Model.Entity.Passport;
using System.Globalization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.DesktopAuth;

public sealed class DesktopTokenService
{
    private const int AccessLifetimeSeconds = 600;
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RefreshLifetime = TimeSpan.FromDays(30);
    private static readonly TimeSpan AuthorizationLifetime = TimeSpan.FromDays(90);

    private readonly AppDbContext database;

    public DesktopTokenService(AppDbContext database)
    {
        this.database = database;
    }

    public static string GetSubject(DesktopGrant grant)
    {
        byte[] key = WebEncoders.Base64UrlDecode(grant.Application.SubjectKey);
        return WebEncoders.Base64UrlEncode(HMACSHA256.HashData(key, Encoding.ASCII.GetBytes(grant.UserId.ToString(CultureInfo.InvariantCulture))));
    }

    public async Task<DesktopTokenResponse?> ExchangeAsync(DesktopTokenRequest request, CancellationToken cancellationToken)
    {
        if (!DesktopProtocol.IsHandle(request.Code) || !DesktopProtocol.IsVerifier(request.CodeVerifier))
        {
            return null;
        }

        string hash = DesktopProtocol.Hash(request.Code!);
        string profileHash = HashProfileCredential(request.Code!);
        Guid? grantId = await database.DesktopGrants
            .Where(grant => (grant.CodeHash == hash || grant.CodeHash == profileHash) && grant.ApplicationId == request.ClientId)
            .Select(grant => (Guid?)grant.Id)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        if (grantId is not Guid id)
        {
            return null;
        }

        using IDbContextTransaction transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockGrantAsync(id, cancellationToken).ConfigureAwait(false);

        DateTime now = DateTime.UtcNow;
        DesktopGrant? grant = await ActiveGrants(now).SingleOrDefaultAsync(item => item.Id == id, cancellationToken).ConfigureAwait(false);
        if (grant is null || grant.CodeHash != (grant.Scopes.HasFlag(DesktopScope.Profile) ? profileHash : hash) || grant.CodeExpiresAt <= now
            || !string.Equals(grant.RedirectUri, request.RedirectUri, StringComparison.Ordinal)
            || !DesktopProtocol.VerifyChallenge(request.CodeVerifier!, grant.Challenge))
        {
            return null;
        }

        grant.CodeHash = null;
        DesktopTokenResponse response = IssueTokens(grant, now);
        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return response;
    }

    public async Task<DesktopTokenResponse?> RefreshAsync(DesktopTokenRequest request, CancellationToken cancellationToken)
    {
        if (!TryHashToken(request.RefreshToken, DesktopProtocol.RefreshPrefix, out string? hash))
        {
            return null;
        }

        string profileHash = HashProfileCredential(request.RefreshToken!);
        var match = await database.DesktopTokens
            .Where(token => (token.Hash == hash || token.Hash == profileHash) && token.IsRefresh && token.Grant.ApplicationId == request.ClientId)
            .Select(token => new { token.GrantId, token.Hash })
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);

        if (match is null)
        {
            return null;
        }

        using IDbContextTransaction transaction = await database.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        await LockGrantAsync(match.GrantId, cancellationToken).ConfigureAwait(false);

        DateTime now = DateTime.UtcNow;
        DesktopGrant? grant = await ActiveGrants(now).SingleOrDefaultAsync(item => item.Id == match.GrantId, cancellationToken).ConfigureAwait(false);
        if (grant is null || match.Hash != (grant.Scopes.HasFlag(DesktopScope.Profile) ? profileHash : hash))
        {
            return null;
        }

        DesktopToken token = await database.DesktopTokens.SingleAsync(token => token.Hash == match.Hash, cancellationToken).ConfigureAwait(false);
        if (token.ConsumedAt is not null)
        {
            grant.RevokedAt = now;
            await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return null;
        }

        if (token.ExpiresAt <= now || grant.ExpiresAt.Subtract(now).TotalSeconds < 1)
        {
            return null;
        }

        token.ConsumedAt = now;
        DesktopTokenResponse response = IssueTokens(grant, now);
        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
        return response;
    }

    public async Task<DesktopGrant?> AuthenticateAsync(string? authorization, CancellationToken cancellationToken)
    {
        const string bearer = "Bearer ";
        if (authorization?.StartsWith(bearer, StringComparison.OrdinalIgnoreCase) != true
            || !TryHashToken(authorization[bearer.Length..], DesktopProtocol.AccessPrefix, out string? hash))
        {
            return null;
        }

        DateTime now = DateTime.UtcNow;
        return await ActiveGrants(now)
            .AsNoTracking()
            .Where(grant => database.DesktopTokens.Any(token => token.GrantId == grant.Id
                && token.Hash == hash && !token.IsRefresh && token.ExpiresAt > now))
            .Include(grant => grant.Application)
            .Include(grant => grant.User)
            .SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
    }

    internal async Task<string> CreateCodeAsync(DesktopChallenge challenge, HutaoUser user, CancellationToken cancellationToken)
    {
        DateTime now = DateTime.UtcNow;
        string code = DesktopProtocol.NewSecret();
        database.DesktopGrants.Add(new()
        {
            Id = Guid.NewGuid(),
            ApplicationId = challenge.ClientId,
            UserId = user.Id,
            SecurityStamp = user.SecurityStamp ?? string.Empty,
            Scopes = challenge.Scopes,
            RedirectUri = challenge.RedirectUri,
            Challenge = challenge.CodeChallenge,
            CodeHash = challenge.Scopes.HasFlag(DesktopScope.Profile) ? HashProfileCredential(code) : DesktopProtocol.Hash(code),
            CodeExpiresAt = now.Add(CodeLifetime),
            CreatedAt = now,
            ExpiresAt = now.Add(AuthorizationLifetime),
        });
        await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return code;
    }

    internal IQueryable<DesktopGrant> ActiveGrants(DateTime now)
    {
        return database.DesktopGrants.Where(grant => grant.RevokedAt == null && grant.ExpiresAt > now
            && grant.Application.DisabledAt == null && grant.SecurityStamp == (grant.User.SecurityStamp ?? string.Empty));
    }

    // Keep the wire format stable while preventing older servers from consuming a code or
    // rotating a refresh token when they cannot report the full scope. ':' is outside Base64URL.
    private static string HashProfileCredential(string value)
    {
        return DesktopProtocol.Hash("profile:" + value);
    }

    private static bool TryHashToken(string? token, string prefix, [NotNullWhen(true)] out string? hash)
    {
        hash = null;
        if (token?.StartsWith(prefix, StringComparison.Ordinal) != true || !DesktopProtocol.IsHandle(token[prefix.Length..]))
        {
            return false;
        }

        hash = DesktopProtocol.Hash(token);
        return true;
    }

    private Task LockGrantAsync(Guid id, CancellationToken cancellationToken)
    {
        // Serialize exchange and rotation with each other and with user revocation.
        return database.DesktopGrants.Where(grant => grant.Id == id)
            .ExecuteUpdateAsync(setters => setters.SetProperty(grant => grant.ExpiresAt, grant => grant.ExpiresAt), cancellationToken);
    }

    private DesktopTokenResponse IssueTokens(DesktopGrant grant, DateTime now)
    {
        int accessSeconds = Math.Min(AccessLifetimeSeconds, (int)(grant.ExpiresAt - now).TotalSeconds);
        DateTime refreshExpiry = now.Add(RefreshLifetime);
        string access = DesktopProtocol.AccessPrefix + DesktopProtocol.NewSecret();
        string refresh = DesktopProtocol.RefreshPrefix + DesktopProtocol.NewSecret();
        database.DesktopTokens.AddRange(
            new DesktopToken { Hash = DesktopProtocol.Hash(access), GrantId = grant.Id, ExpiresAt = now.AddSeconds(accessSeconds) },
            new DesktopToken
            {
                Hash = grant.Scopes.HasFlag(DesktopScope.Profile) ? HashProfileCredential(refresh) : DesktopProtocol.Hash(refresh),
                GrantId = grant.Id,
                IsRefresh = true,
                ExpiresAt = refreshExpiry < grant.ExpiresAt ? refreshExpiry : grant.ExpiresAt,
            });

        return new()
        {
            AccessToken = access,
            RefreshToken = refresh,
            ExpiresIn = accessSeconds,
            Scope = DesktopProtocol.FormatScope(grant.Scopes),
        };
    }
}
