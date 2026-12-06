// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Snap.Hutao.Server.Controller.Filter;
using Snap.Hutao.Server.Model.ClientUserAgent;
using Snap.Hutao.Server.Model.Entity;
using Snap.Hutao.Server.Model.Entity.Passport;
using Snap.Hutao.Server.Service.ClientUserAgent;
using Swashbuckle.AspNetCore.Annotations;
using System.Security.Claims;

namespace Snap.Hutao.Server.Controller;

[ApiController]
[ApiExplorerSettings(GroupName = "ClientUserAgentAdmin")]
[Authorize(AuthenticationSchemes = ClientUserAgentAdminAuthentication.Scheme)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[DisableCors]
[Route("admin/user-agent/api")]
public sealed class ClientUserAgentAdminController : ControllerBase
{
    private readonly ClientUserAgentService policyService;
    private readonly UserManager<HutaoUser> users;
    private readonly EndpointDataSource endpoints;

    public ClientUserAgentAdminController(ClientUserAgentService policyService, UserManager<HutaoUser> users, EndpointDataSource endpoints)
    {
        this.policyService = policyService;
        this.users = users;
        this.endpoints = endpoints;
    }

    [AllowAnonymous]
    [HttpGet("antiforgery")]
    [SwaggerOperation(Summary = "获取后台表单令牌", Description = "保留响应 Cookie，并将 token 放入后续写请求的 X-Hutao-CSRF 请求头。登录后重新获取。")]
    public IActionResult GetAntiforgery([FromServices] IAntiforgery antiforgery)
    {
        return Ok(new { token = antiforgery.GetAndStoreTokens(HttpContext).RequestToken });
    }

    [AllowAnonymous]
    [EnableRateLimiting(ClientUserAgentAdminAuthentication.LoginRateLimit)]
    [HttpPost("login")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "登录 UA 管理后台", Description = "提交维护者的 UserName（胡桃账号邮箱）与 Password。使用 HTTPS，附上 X-Hutao-CSRF，登录成功后保留后台会话 Cookie。")]
    public async Task<IActionResult> LoginAsync([FromBody] ClientUserAgentAdminLogin login)
    {
        HutaoUser? user = await users.FindByNameAsync(login.UserName.Trim()).ConfigureAwait(false);
        if (user is null || !await users.CheckPasswordAsync(user, login.Password).ConfigureAwait(false) || !user.IsMaintainer)
        {
            return Unauthorized(new { message = "无法登录，请检查账号、密码及维护者权限。" });
        }

        ClaimsIdentity identity = new(
            [
                new(ClaimTypes.NameIdentifier, await users.GetUserIdAsync(user).ConfigureAwait(false)),
                new(ClientUserAgentAdminAuthentication.SecurityStampClaim, await users.GetSecurityStampAsync(user).ConfigureAwait(false)),
            ],
            ClientUserAgentAdminAuthentication.Scheme);
        await HttpContext.SignInAsync(ClientUserAgentAdminAuthentication.Scheme, new ClaimsPrincipal(identity)).ConfigureAwait(false);
        return NoContent();
    }

    [HttpPost("logout")]
    [SwaggerOperation(Summary = "退出 UA 管理后台", Description = "使用后台会话 Cookie 和 X-Hutao-CSRF 退出当前浏览器会话。")]
    public async Task<IActionResult> LogoutAsync()
    {
        await HttpContext.SignOutAsync(ClientUserAgentAdminAuthentication.Scheme).ConfigureAwait(false);
        return NoContent();
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查看 UA 校验状态与允许规则", Description = "使用后台会话 Cookie 查询总开关、每个受管接口的 ID 和开关、当前修订号及现有规则。")]
    public async Task<IActionResult> GetPolicyAsync(CancellationToken cancellationToken)
    {
        if (await policyService.ReadPolicyAsync(cancellationToken).ConfigureAwait(false) is not { } policy)
        {
            return ClientUserAgentService.PolicyUnavailable(HttpContext);
        }

        HashSet<string>? enabledEndpoints = ClientUserAgentService.ReadEnabledEndpoints(policy);
        var endpointSettings = ClientUserAgentEndpoints.List(endpoints).OrderBy(endpoint => endpoint.Id[(endpoint.Id.IndexOf(' ') + 1)..], StringComparer.OrdinalIgnoreCase)
            .Select(endpoint => new { id = endpoint.Id, enabled = enabledEndpoints?.Contains(endpoint.Id) != false, desktopBranchOnly = endpoint.DesktopBranchOnly });
        return Ok(new { enabled = policy.Enabled, revision = policy.Revision, endpoints = endpointSettings, rules = ClientUserAgentService.ReadRules(policy) });
    }

    [HttpPut("settings")]
    [SwaggerOperation(Summary = "设置桌面 UA 校验总开关", Description = "提交 Enabled 和查询策略时收到的 Revision，附上后台会话和 X-Hutao-CSRF。如果策略已更新，服务器返回 409，请重新查询并核对规则。总开关开启时，仅开启了校验的接口会检查 UA。")]
    public async Task<IActionResult> SetEnabledAsync([FromBody] ClientUserAgentSettings settings, CancellationToken cancellationToken)
    {
        if (await policyService.ReadPolicyAsync(cancellationToken).ConfigureAwait(false) is not { } policy)
        {
            return ClientUserAgentService.PolicyUnavailable(HttpContext);
        }

        if (settings.Revision != policy.Revision)
        {
            return Conflict(new { message = "策略已更新，请核对当前规则后重新确认开关。" });
        }

        policy.Enabled = settings.Enabled.GetValueOrDefault();
        return await SaveAsync(policy, ClientUserAgentService.ReadRules(policy), cancellationToken).ConfigureAwait(false);
    }

    [HttpPut("endpoints")]
    [SwaggerOperation(Summary = "设置单个桌面接口的 UA 校验开关", Description = "提交查询策略时返回的 EndpointId 和 Revision，以及该接口的 Enabled 状态。使用后台会话和 X-Hutao-CSRF。收到 409 时重新查询并核对策略后提交。")]
    public async Task<IActionResult> SetEndpointAsync([FromBody] ClientUserAgentEndpointSettings settings, CancellationToken cancellationToken)
    {
        if (await policyService.ReadPolicyAsync(cancellationToken).ConfigureAwait(false) is not { } policy)
        {
            return ClientUserAgentService.PolicyUnavailable(HttpContext);
        }

        if (settings.Revision != policy.Revision)
        {
            return Conflict(new { message = "策略已更新，请核对当前规则后重新确认开关。" });
        }

        string[] ids = ClientUserAgentEndpoints.List(endpoints).Select(endpoint => endpoint.Id).ToArray();
        string? id = ids.FirstOrDefault(id => string.Equals(id, settings.EndpointId, StringComparison.OrdinalIgnoreCase));
        if (id is null)
        {
            return BadRequest(new { message = "该接口无法配置桌面 UA 校验。" });
        }

        HashSet<string> enabledEndpoints = ClientUserAgentService.ReadEnabledEndpoints(policy) ?? new(ids, StringComparer.OrdinalIgnoreCase);
        if (settings.Enabled == true)
        {
            enabledEndpoints.Add(id);
        }
        else
        {
            enabledEndpoints.Remove(id);
        }

        policy.EnabledEndpointsJson = JsonSerializer.Serialize(enabledEndpoints.Order(StringComparer.OrdinalIgnoreCase));
        return await SaveAsync(policy, ClientUserAgentService.ReadRules(policy), cancellationToken).ConfigureAwait(false);
    }

    [HttpPost("rules")]
    [SwaggerOperation(Summary = "新增允许的客户端", Description = "提交 ClientName、Mode（Any、GreaterThan 或 Range）和所需的 SemVer 端点。使用后台会话及 X-Hutao-CSRF。")]
    public Task<IActionResult> AddRuleAsync([FromBody] ClientUserAgentRule rule, CancellationToken cancellationToken)
    {
        return WriteRuleAsync(null, rule, cancellationToken);
    }

    [HttpPut("rules/{id:guid}")]
    [SwaggerOperation(Summary = "修改允许的客户端", Description = "指定规则 id，并提交新的客户端名称及完整版本条件。使用后台会话及 X-Hutao-CSRF。")]
    public Task<IActionResult> UpdateRuleAsync(Guid id, [FromBody] ClientUserAgentRule rule, CancellationToken cancellationToken)
    {
        return WriteRuleAsync(id, rule, cancellationToken);
    }

    [HttpDelete("rules/{id:guid}")]
    [SwaggerOperation(Summary = "删除允许的客户端", Description = "指定规则 id，并通过查询参数 revision 传入查看规则时返回的修订号。使用后台会话与 X-Hutao-CSRF。收到 409 时请重新核对规则后确认删除。删除最后一条规则时，校验开关保持原状态。")]
    public async Task<IActionResult> DeleteRuleAsync(Guid id, [FromQuery][Required] Guid? revision, CancellationToken cancellationToken)
    {
        if (await policyService.ReadPolicyAsync(cancellationToken).ConfigureAwait(false) is not { } policy)
        {
            return ClientUserAgentService.PolicyUnavailable(HttpContext);
        }

        if (revision != policy.Revision)
        {
            return Conflict(new { message = "策略已更新，请核对当前规则后重新确认删除。" });
        }

        List<ClientUserAgentRule> rules = ClientUserAgentService.ReadRules(policy);
        if (rules.RemoveAll(rule => rule.Id == id) == 0)
        {
            return NotFound(new { message = "规则不存在。" });
        }

        return await SaveAsync(policy, rules, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IActionResult> WriteRuleAsync(Guid? id, ClientUserAgentRule rule, CancellationToken cancellationToken)
    {
        if (ClientUserAgentService.ValidateRule(rule) is { } error)
        {
            return BadRequest(new { message = error });
        }

        if (await policyService.ReadPolicyAsync(cancellationToken).ConfigureAwait(false) is not { } policy)
        {
            return ClientUserAgentService.PolicyUnavailable(HttpContext);
        }

        List<ClientUserAgentRule> rules = ClientUserAgentService.ReadRules(policy);
        int existing = id.HasValue ? rules.FindIndex(candidate => candidate.Id == id.Value) : -1;
        if (id.HasValue && existing < 0)
        {
            return NotFound(new { message = "规则不存在。" });
        }

        if (rules.Any(candidate => candidate.Id != id && string.Equals(candidate.ClientName, rule.ClientName, StringComparison.OrdinalIgnoreCase)))
        {
            return Conflict(new { message = "此客户端已有规则。" });
        }

        ClientUserAgentRule updated = rule with
        {
            Id = id ?? Guid.NewGuid(),
            MinimumVersion = rule.Mode == ClientVersionMode.Any ? null : rule.MinimumVersion,
            MaximumVersion = rule.Mode == ClientVersionMode.Range ? rule.MaximumVersion : null,
        };

        if (existing < 0)
        {
            rules.Add(updated);
        }
        else
        {
            rules[existing] = updated;
        }

        return await SaveAsync(policy, rules, cancellationToken).ConfigureAwait(false);
    }

    private async Task<IActionResult> SaveAsync(ClientUserAgentPolicy policy, List<ClientUserAgentRule> rules, CancellationToken cancellationToken)
    {
        try
        {
            await policyService.SaveAsync(policy, rules, cancellationToken).ConfigureAwait(false);
            return NoContent();
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { message = "其他管理员已更新规则，请刷新后重试。" });
        }
        catch (DbUpdateException)
        {
            return ClientUserAgentService.PolicyUnavailable(HttpContext);
        }
    }
}
