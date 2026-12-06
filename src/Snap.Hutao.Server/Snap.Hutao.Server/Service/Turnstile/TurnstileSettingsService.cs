// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.DataProtection;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.WebPortal;
using Snap.Hutao.Server.Option;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;

namespace Snap.Hutao.Server.Service.Turnstile;

public sealed class TurnstileSettingsService
{
    private readonly AppDbContext context;
    private readonly AppOptions appOptions;
    private readonly IDataProtector protector;

    public TurnstileSettingsService(AppDbContext context, AppOptions appOptions, IDataProtectionProvider dataProtection)
    {
        this.context = context;
        this.appOptions = appOptions;
        protector = dataProtection.CreateProtector("Snap.Hutao.Server.Turnstile.Secret.v1");
    }

    public async Task<TurnstilePolicy?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            TurnstileSettings? row = await context.TurnstileConfigurations.AsNoTracking()
                .SingleOrDefaultAsync(config => config.Id == TurnstileSettings.SettingsId, cancellationToken).ConfigureAwait(false);
            return row is null ? null : Resolve(row);
        }
        catch (Exception exception) when (exception is DbException or InvalidOperationException or JsonException)
        {
            return null;
        }
    }

    public async Task<TurnstileUpdateResult> UpdateAsync(TurnstileSettingsUpdate update, CancellationToken cancellationToken)
    {
        TurnstileSettings? row = await context.TurnstileConfigurations
            .SingleOrDefaultAsync(config => config.Id == TurnstileSettings.SettingsId, cancellationToken).ConfigureAwait(false);
        if (row is null)
        {
            return TurnstileUpdateResult.Unavailable;
        }

        if (row.Revision != update.Revision)
        {
            return TurnstileUpdateResult.Conflict;
        }

        List<string> allowed = [];
        IdnMapping names = new() { UseStd3AsciiRules = true };
        foreach (string? input in update.AllowedHostnames)
        {
            string host = input?.Trim() ?? string.Empty;
            if (host.Length is 0 or > 253 || host.EndsWith('.') || Uri.CheckHostName(host) != UriHostNameType.Dns)
            {
                return TurnstileUpdateResult.Invalid;
            }

            try
            {
                allowed.Add(names.GetAscii(host).ToLowerInvariant());
            }
            catch (ArgumentException)
            {
                return TurnstileUpdateResult.Invalid;
            }
        }

        string siteKey = update.SiteKey?.Trim() ?? string.Empty;
        string? newSecret = update.SecretKey?.Trim();
        bool replaceSecret = !string.IsNullOrEmpty(newSecret);
        string secret = replaceSecret ? newSecret! : GetSecret(row);
        if (siteKey.Any(char.IsWhiteSpace) || secret.Any(char.IsWhiteSpace)
            || (update.Enabled == true && (siteKey.Length == 0 || secret.Length == 0 || allowed.Count == 0)))
        {
            return TurnstileUpdateResult.Invalid;
        }

        row.Enabled = update.Enabled.GetValueOrDefault();
        row.SiteKey = siteKey;
        row.AllowedHostnamesJson = JsonSerializer.Serialize(allowed.Distinct(StringComparer.Ordinal));
        row.Revision = Guid.NewGuid();
        if (replaceSecret || row.ProtectedSecretKey is null)
        {
            row.ProtectedSecretKey = protector.Protect(secret);
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return TurnstileUpdateResult.Saved;
        }
        catch (DbUpdateConcurrencyException)
        {
            return TurnstileUpdateResult.Conflict;
        }
    }

    private TurnstilePolicy Resolve(TurnstileSettings row)
    {
        TurnstileOptions deployment = appOptions.GetTurnstileOptions();
        return new()
        {
            Revision = row.Revision,
            Required = row.Enabled ?? appOptions.Turnstile.Enabled,
            Widget = new()
            {
                SiteKey = row.SiteKey ?? deployment.SiteKey,
                SecretKey = GetSecret(row),
                AllowedHostnames = row.AllowedHostnamesJson is { } json
                    ? JsonSerializer.Deserialize<string[]>(json) ?? []
                    : deployment.AllowedHostnames,
            },
        };
    }

    private string GetSecret(TurnstileSettings row)
    {
        if (row.ProtectedSecretKey is null)
        {
            return appOptions.GetTurnstileOptions().SecretKey;
        }

        try
        {
            return protector.Unprotect(row.ProtectedSecretKey);
        }
        catch (CryptographicException)
        {
            return string.Empty;
        }
    }
}
