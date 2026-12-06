// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Extensions.Primitives;
using Semver;
using Snap.Hutao.Server.Model.ClientUserAgent;
using Snap.Hutao.Server.Model.Context;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Response;
using System.Data.Common;

namespace Snap.Hutao.Server.Service.ClientUserAgent;

public sealed class ClientUserAgentService
{
    private readonly AppDbContext dbContext;

    public ClientUserAgentService(AppDbContext dbContext)
    {
        this.dbContext = dbContext;
    }

    public static string? ValidateRule(ClientUserAgentRule rule)
    {
        if (rule.ClientName is not { Length: > 0 and <= 128 }
            || rule.ClientName.Trim().Length != rule.ClientName.Length
            || rule.ClientName.Any(character => character is < ' ' or > '~' or '/' or ','))
        {
            return "请输入有效的客户端名称（最多 128 个 ASCII 字符，不能包含斜线或逗号）。";
        }

        if (rule.Mode == ClientVersionMode.Any)
        {
            return null;
        }

        if (!SemVersion.TryParse(rule.MinimumVersion, SemVersionStyles.Strict, out SemVersion? minimum))
        {
            return "请输入有效的 SemVer 下限，例如 1.17.1。";
        }

        if (rule.Mode == ClientVersionMode.GreaterThan)
        {
            return null;
        }

        if (rule.Mode != ClientVersionMode.Range || !SemVersion.TryParse(rule.MaximumVersion, SemVersionStyles.Strict, out SemVersion? maximum))
        {
            return "请选择有效的版本条件及 SemVer 上限。";
        }

        int comparison = minimum.ComparePrecedenceTo(maximum);
        return comparison > 0 || (comparison == 0 && !(rule.IncludeMinimum && rule.IncludeMaximum))
            ? "版本区间必须至少包含一个版本。"
            : null;
    }

    public static List<ClientUserAgentRule> ReadRules(ClientUserAgentPolicy policy)
    {
        return JsonSerializer.Deserialize<List<ClientUserAgentRule>>(policy.RulesJson)!;
    }

    public static HashSet<string>? ReadEnabledEndpoints(ClientUserAgentPolicy policy)
    {
        return policy.EnabledEndpointsJson is { } json
            ? new(JsonSerializer.Deserialize<string[]>(json)!, StringComparer.OrdinalIgnoreCase)
            : null;
    }

    public static JsonResult PolicyUnavailable(HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return new(new Response(ReturnCode.InternalStateException, "暂时无法读取或保存 UA 策略，请联系运维检查策略存储。"))
        {
            StatusCode = StatusCodes.Status503ServiceUnavailable,
        };
    }

    public async Task<ClientUserAgentPolicy?> ReadPolicyAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await dbContext.ClientUserAgentPolicies.SingleOrDefaultAsync(policy => policy.Id == ClientUserAgentPolicy.PolicyId, cancellationToken).ConfigureAwait(false);
        }
        catch (DbException)
        {
            return null;
        }
    }

    public async Task SaveAsync(ClientUserAgentPolicy policy, List<ClientUserAgentRule> rules, CancellationToken cancellationToken)
    {
        policy.RulesJson = JsonSerializer.Serialize(rules);
        policy.Revision = Guid.NewGuid();
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IActionResult?> CheckAsync(HttpContext context, string endpointId)
    {
        if (await ReadPolicyAsync(context.RequestAborted).ConfigureAwait(false) is not { } policy)
        {
            return PolicyUnavailable(context);
        }

        if (!policy.Enabled || ReadEnabledEndpoints(policy)?.Contains(endpointId) == false)
        {
            return null;
        }

        StringValues headers = context.Request.Headers.UserAgent;
        if (headers.Count != 1 || headers[0] is not { Length: > 0 } header || header.Contains(','))
        {
            return Reject(context, ReturnCode.ClientUserAgentNotAllowed, "客户端不受支持，请使用获准的胡桃客户端。");
        }

        int separator = header.IndexOf('/');
        string name = separator < 0 ? header : header[..separator];
        string version = separator < 0 ? string.Empty : header[(separator + 1)..];
        ClientUserAgentRule? rule = ReadRules(policy).Find(rule => string.Equals(rule.ClientName, name, StringComparison.OrdinalIgnoreCase));
        if (rule is null || (separator >= 0 && (version.Length == 0 || version.Any(character => !char.IsAsciiLetterOrDigit(character) && character is not ('.' or '-' or '+' or '_')))))
        {
            return Reject(context, ReturnCode.ClientUserAgentNotAllowed, "客户端不受支持，请使用获准的胡桃客户端。");
        }

        if (rule.Mode == ClientVersionMode.Any || IsVersionAllowed(rule, version))
        {
            return null;
        }

        return Reject(context, ReturnCode.ClientVersionNotAllowed, "客户端版本不符合要求，请更换为受支持的版本。");
    }

    private static bool IsVersionAllowed(ClientUserAgentRule rule, string version)
    {
        if (string.Equals(rule.ClientName, "Snap Hutao", StringComparison.OrdinalIgnoreCase)
            && version.EndsWith(".0", StringComparison.Ordinal)
            && version.Count(character => character == '.') == 3
            && version.All(character => char.IsAsciiDigit(character) || character == '.'))
        {
            version = version[..^2];
        }

        if (!SemVersion.TryParse(version, SemVersionStyles.Strict, out SemVersion? actual))
        {
            return false;
        }

        int lower = actual.ComparePrecedenceTo(SemVersion.Parse(rule.MinimumVersion!, SemVersionStyles.Strict));
        if (rule.Mode == ClientVersionMode.GreaterThan)
        {
            return lower > 0;
        }

        int upper = actual.ComparePrecedenceTo(SemVersion.Parse(rule.MaximumVersion!, SemVersionStyles.Strict));
        return (lower > 0 || (lower == 0 && rule.IncludeMinimum)) && (upper < 0 || (upper == 0 && rule.IncludeMaximum));
    }

    private static IActionResult Reject(HttpContext context, ReturnCode code, string message)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Response.Fail(code, message);
    }
}
