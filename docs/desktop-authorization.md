# 胡桃通行证桌面授权

桌面应用通过系统浏览器登录胡桃云，通过本机 HTTP 环回或应用自定义协议接收一次性授权码，再通过 HTTPS 换取可续期的访问凭据。用户可以使用通行证密码、GitHub 或 Discord 登录，并在胡桃云确认账号、应用和权限。

## 登记应用

已取得开发者许可的通行证可在「开发者平台」提交应用名称、发布者、项目主页、回调地址和所需权限。审核通过后，在「我的应用」获取公开的 `client_id`。应用卡片的「接入指南」会按该应用填写授权与换码示例。维护者也可在「维护者工具 → 桌面应用」直接登记已审核的应用。桌面应用使用 PKCE，无需打包客户端密钥。

- HTTP 环回使用 `http://127.0.0.1/hutao/callback` 或 `http://[::1]/hutao/callback`。允许在登记时输入端口，服务端只保存环回 IP 和路径。每次发起登录时填入已成功绑定的本机端口，环回 IP 与路径须与登记一致。
- 自定义协议使用应用已在系统注册的地址，例如 `teyvatguide://oauth/hutao/callback` 或 `com.example.app:/oauth2redirect`。登记保存完整地址，授权时须逐字匹配。使用应用自己的协议名，新协议建议采用自有域名的反向命名。保留的浏览器和系统协议不可登记。
- 登记地址禁止包含查询参数或片段。自定义协议的地址也不接受端口。

| 权限 | 可调用的功能 |
| --- | --- |
| `identity` | 获取当前用户在本应用中的稳定标识 |
| `profile` | 读取通行证邮箱、邮箱验证状态、GitHub 绑定状态及已绑定的 GitHub 用户名 |
| `gacha.read` | 查询当前用户的祈愿备份并分页读取 |
| `gacha.upload` | 为当前用户上传祈愿记录。服务端同时验证账号权益 |
| `gacha.delete` | 永久删除指定 UID 的整份云备份，包括胡桃和其他应用上传的记录。需要有效祈愿云权益 |

## 关联已有应用与申请新增权限

如果维护者直接登记的应用没有出现在「开发者平台 → 我的应用」，请联系维护者核实项目归属，提供原 Client ID 和持证开发者的通行证 ID。无需重新登记。

1. 维护者在「维护者工具 → 桌面应用 → 已登记的应用」中按 Client ID 核对应用，选择「关联开发者」。只有启用且当前无归属的应用可关联。原所有者注销通行证后应用也可能没有归属，须独立核实接手人。仅撤销开发者许可会保留归属。
2. 通过通行证 ID 或邮箱查找持证开发者。核对应用名称、Client ID、开发者 ID 和邮箱后确认。关联会授予完整的所有者权限，包括停用整个应用。不能覆盖已有所有者。关联本身不会改变任何应用权限或用户授权。若提示状态已更改，即使应用再次显示无归属，也需重新核实项目归属并选择开发者。
3. 开发者在「我的应用」找到原 Client ID，在「已获批权限」下选择「申请新增权限」，仅勾选需要的新增项。例如已有其他四项权限时，可单独申请 `profile`。同一应用一次只能有一份待审扩权申请，与新应用申请共用每位开发者五份待审额度。可在同一张卡查看进度和历史，拒绝后可再次提交。停用应用会关闭其待审扩权申请并释放名额。
4. 维护者批准后，Client ID、回调地址和用户标识保持不变。应用要使用新增权限，必须重新发起浏览器授权并取得用户同意。原访问令牌及其续期结果只保留原权限。客户端应仅在用户需要删除功能时申请 `gacha.delete`，获准后服务端不会逐次弹窗。

## 发起授权与换取令牌

向胡桃云发出的接口请求统一使用 HTTPS。回到应用时使用已登记的自定义协议或当次本机 HTTP 环回地址。

1. 使用 HTTP 环回时，只监听环回接口并使用系统分配的空闲端口。使用自定义协议时，在系统中登记处理程序并接收传给应用的 URI。生成至少 128 位随机 `state` 和 43 至 128 个字符的 PKCE `code_verifier`，保存在当前登录操作中。对 verifier 计算 SHA-256，再进行无填充的 Base64URL 编码，得到 `code_challenge`。
2. 用系统浏览器打开 `GET /api/desktop-auth/authorize`，按下表发送查询参数。对每个值做查询字符串编码。
3. HTTP 环回会直接跳转。使用自定义协议时，用户确认或取消后点击「返回应用」。应用收到回调后核对 `state`。成功返回 `code`，取消返回 `error=access_denied`。等待超时或浏览器关闭后可重新发起授权。如果使用本地监听，应结束当次监听。
4. 使用 `POST /api/desktop-auth/token` 和 `application/x-www-form-urlencoded` 提交 `grant_type=authorization_code`、`client_id`、原始 `redirect_uri`、`code`、`code_verifier`。授权码签发后两分钟内可使用一次。HTTPS 响应返回 `access_token`、`refresh_token`、`token_type`、`expires_in`（秒）和实际取得的 `scope`。

| 授权参数 | 值 |
| --- | --- |
| `response_type` | `code` |
| `client_id` | 应用审核通过后发放的客户端 ID |
| `redirect_uri` | 当次带端口的环回 URL，例如 `http://127.0.0.1:49152/hutao/callback`，或已登记的完整自定义协议地址 |
| `scope` | 空格分隔的所需权限，例如 `identity gacha.read gacha.upload` |
| `state` | 22 至 128 个 Base64URL 字符。示例对 32 个随机字节做 Base64URL 编码 |
| `code_challenge_method` | `S256` |
| `code_challenge` | 由当前 verifier 计算的 PKCE challenge |

[原生应用的自定义协议回调](https://www.rfc-editor.org/rfc/rfc8252.html#section-7.1) · [HTTP 环回回调](https://www.rfc-editor.org/rfc/rfc8252.html#section-7.3)

## 读取账号资料与同步祈愿记录

回调和换码响应都不包含用户资料。仅需识别账号时，申请 `identity` 并用 `GET /me` 返回的 `sub` 关联本地账号。还需要展示邮箱或 GitHub 用户名时，同时申请 `profile` 并调用 `GET /profile`。两项权限彼此独立，邮箱和用户名可能变化。

将访问凭据放在 `Authorization: Bearer <access_token>`。第三方资源接口位于 `/api/desktop-auth` 下。

| 请求 | 权限 | 结果 |
| --- | --- | --- |
| `GET /me` | `identity` | `sub` 是用户在同一个 `client_id` 下的稳定标识，可用作客户端的账号键 |
| `GET /profile` | `profile` | 返回 `email`、`emailVerified`、`githubLinked` 和 `githubAccount`。已绑定 GitHub 时 `githubAccount.username` 为登录名，否则 `githubAccount` 为 `null` |
| `GET /gacha/entries` | `gacha.read` | 当前账号的 `Uid`、`ItemCount` 与 `Excluded` |
| `GET /gacha/records/{uid}` | `gacha.read` | 最多 1,000 条，按记录 ID 降序。若返回 `NextBeforeId`，作为下一次查询的 `beforeId` |
| `POST /gacha/records` | `gacha.upload` | 提交一个 UID 和 1 至 5,000 条记录，返回本次新增的 `saveCount` |
| `GET /gacha/upload-status` | `gacha.upload` | 返回布尔字段 `canUpload`，上传时会再次检查权益 |
| `POST /gacha/export` | `gacha.read` | 提交 `{"Uids":["100000003"]}`，下载完整 UIGF v4.1 JSON。每次 1 至 100 个 UID、最多 25,000 条合并记录。超出记录上限返回 413 `export_too_large`，可减少 UID 或改用分页读取。每个服务实例最多同时处理两份 OAuth 导出，繁忙时返回 429 并提供 `Retry-After`。混入其他账号或已不存在的 UID 时整批返回 403 |
| `DELETE /gacha/records/{uid}` | `gacha.delete` | 需要有效祈愿云权益。删除当前账号该 UID 在两种来源中的记录。成功或没有记录均返回 204；不支持批量删除，不更改共享统计的 UID 排除标记 |

`GET /profile` 只返回账号资料所需字段，不包含密码状态或 GitHub 绑定标识。邮箱属于个人信息，应用应仅在需要时申请 `profile` 权限。

云服务到期后，应用仍可读取和导出用户保留的备份。OAuth 导出独立于网页导出开关。上传沿用祈愿云权益、UID 数量及数据校验。同一账号对已保存记录 ID 的重试保留已存记录。第三方上传仅进入当前通行证的备份，独立于旧客户端写入和共享祈愿统计。同一账号、UID 和 ID 有两种来源时，读取优先采用旧客户端记录。分页、比较或保存 ID 时使用十进制字符串或 64 位整数，避免 JavaScript `number` 精度丢失。

上传会先校验整批记录能否转换为 UIGF。第二个角色活动祈愿使用 `GachaType: 400` 和 `QueryType: 301`。下面的示例仅演示字段格式。

```json
{
  "Uid": "100000003",
  "Items": [
    {
      "Id": "9007199254740997",
      "GachaType": 301,
      "QueryType": 301,
      "ItemId": 10000002,
      "Time": "2026-12-07T12:00:00+08:00"
    }
  ]
}
```

## 持续登录与错误处理

- 访问令牌有效期最多 10 分钟。在到期前，用同一个 HTTPS 表单端点提交 `grant_type=refresh_token`、`client_id` 和当前 `refresh_token`。每次续期成功后，立即保存新刷新令牌。对同一授权串行续期，并使用操作系统的安全凭据存储。
- 刷新令牌空闲有效期为 30 天，单次授权最长 90 天。检测到已轮换的刷新令牌再次使用时，服务端撤销该次授权。令牌端点明确返回 `429 slow_down` 时，会在消费刷新令牌前拒绝请求，客户端可保留会话并按 `Retry-After` 等待。刷新结果丢失或无法确认时，请让用户重新发起登录。
- `invalid_grant` 表示授权码或刷新令牌不可用。检查当次地址和 PKCE 参数，或重新授权。资源接口返回 `401 invalid_token` 时检查是否到期或撤销。刷新也失败时重新授权。
- `403 insufficient_scope` 表示权限缺失，`403 gacha_upload_unavailable` 表示当前账号没有上传权益。`403 gacha_delete_unavailable` 表示当前账号没有删除所需的权益；导出时 `403 export_ownership` 表示所选 UID 不能全部读取，`422 invalid_records` 表示所选数据不能转换为 UIGF。其他常见错误包括 `404`（当前账号没有指定 UID 的备份）、`409 uid_limit`、`429`（按 `Retry-After` 等待）和 `503`（稍后重试）。
- 用户可在「个人中心 → 已授权的桌面应用」撤销应用。开发者可在「我的应用」停用自己拥有的应用，维护者可在后台停用任一应用。撤销或停用完成后，服务端拒绝下一次换码、续期和访问请求。

## 运行 Windows 示例

此示例通过 HTTP 环回接收授权码。使用 .NET 11 SDK，并为示例登记 `http://127.0.0.1/hutao/callback`，授予 `identity gacha.read gacha.upload`，并使用隔离测试账号。示例通过 Windows DPAPI 保存凭据，使用真实的临时环回端口和默认浏览器。

```powershell
$hutaoClientId = '替换为维护者发放的客户端 ID'
dotnet run --project samples/DesktopAuthorization -- https://hutao.example $hutaoClientId sign-in
dotnet run --project samples/DesktopAuthorization -- https://hutao.example $hutaoClientId me
dotnet run --project samples/DesktopAuthorization -- https://hutao.example $hutaoClientId entries
dotnet run --project samples/DesktopAuthorization -- https://hutao.example $hutaoClientId read 100000003
dotnet run --project samples/DesktopAuthorization -- https://hutao.example $hutaoClientId upload wishes.json
```

普通 `sign-in` 不申请资料权限。需要资料的已有应用先在「我的应用」申请新增 `profile` 权限，审批通过后再重新授权。可同时传入 `--profile` 和 `--allow-delete`，前提是两项权限均已获批。

```powershell
dotnet run --project samples/DesktopAuthorization -- https://hutao.example $hutaoClientId sign-in --profile
dotnet run --project samples/DesktopAuthorization -- https://hutao.example $hutaoClientId profile
```

`upload-status` 查询上传资格，`export <uid>` 将 UIGF 文件内容写入标准输出。普通 `sign-in` 不申请删除权限；在应用获批后，使用 `sign-in --allow-delete` 重新授权，再用 `delete <uid>` 删除隔离测试账号指定 UID 的整份备份。请勿用生产档案试运行删除命令。

执行 `read` 会将记录逐条输出为 JSON 行，`upload` 接受上一节的 JSON 结构。示例需要系统信任胡桃云站点的 HTTPS 证书。

## 部署

在各服务实例应用 `AddDesktopApplicationAuthorization`、`AddDesktopGachaBackups` 和 `AddDeveloperPlatform` 迁移后开放接入。开发者平台的单独回滚见 [部署说明](../README.md#开发者平台)。沿用胡桃云的 HTTPS、可信代理、Data Protection 和 Redis 配置。入口与应用日志应避开桌面授权请求查询、凭据和祈愿请求正文。

升级时先应用 `AddDesktopScopeRequests`，历史申请继续作为新应用登记记录。混合版本期间，在入口暂停扩权提交（`POST /api/web/account/developer-applications/{clientId}/scope-requests`）及新权限的申请和审批；全部实例升级后再开放，避免旧版审核程序将扩权申请批准为新应用。

全部实例和网页升级后再开放 `profile` 申请、登记、审批和授权。含 `profile` 的授权请求使用 `v3_` 前缀，旧页面或旧服务端会拒绝。新页面在批准时提交实际显示的权限，旧页面无法批准含 `profile` 的请求或申请。

### 回滚

**回滚到不支持 `profile` 的版本时**，先关闭桌面应用申请、扩权、登记和 `GET /api/desktop-auth/authorize`，等待在途请求结束。由新版处理完或拒绝所有含 `profile` 的待审登记和扩权申请，再暂停审批并等在途审批完成。确认队列中不再有这些申请后，才可恢复旧版审批。含 `profile` 的新应用登记使用独立待审状态，旧版无法批准，也无法正确列出、计数或在撤销开发者身份时关闭它们。若需保留待审申请，申请列表、提交、审批和开发者身份变更须继续由新版处理或返回 HTTP 503。

将 `GET/POST /api/web/desktop-authorization/{requestId}` 留在新版处理，直到待确认请求全部完成或过期（停止发起后最多 10 分钟）。也可以先在入口拒绝这些请求并等在途确认结束，再切换旧版。切换后用户可从应用重新发起授权。

需要保持换码和续期可用时，将 `POST /api/desktop-auth/token` 留在支持 `profile` 的实例上。无法保留新版时，旧版对含 `profile` 的授权码和刷新令牌返回 `invalid_grant`，不会消费凭据或签发权限不完整的响应。可以在入口暂返 HTTP 503，避免客户端误判授权已失效。回滚不会撤销已有授权，重新升级后仍有效的凭据可继续使用。若需永久收回访问权，先撤销授权或停用应用。

回滚本次扩权功能前，关闭扩权申请、桌面应用登记及审批入口，等待在途请求结束。保留迁移时，不要让旧版审核程序接手含扩权申请的队列。

只回滚应用且保留扩权申请期间，开发者的 `POST /api/web/account/developer-applications/{clientId}/disable` 和维护者的 `POST /api/web/maintenance/desktop-applications/{clientId}/disable` 都应继续交给能同时关闭待审扩权申请的实例处理。没有这类实例时，先将这两个入口设为 HTTP 503 并等待在途请求完成，再切换版本。若旧实例已经停用了应用，重新升级后由维护者对受影响的 Client ID 再调用一次停用接口，确认其待审扩权申请已关闭，再开放审批与提交。

**同时降级 `AddDesktopScopeRequests` 时**，按以下顺序切换停用和审批入口。

1. 保持新申请入口关闭。由新版处理完或拒绝仍待审且含删除权限的新应用登记，再暂停审批，等待在途审批完成。
2. 在入口对上述开发者和维护者两个停用接口都返回 HTTP 503，并等待已转发的停用请求全部结束，包括仍由新版实例处理的请求。
3. 备份应用、申请及授权数据，然后降级迁移。降级会删除扩权申请、对应的审批历史及 `TargetClientId` 列，保留原应用及祈愿备份。
4. 确认降级成功后，将两个停用接口切换到兼容降级后表结构的旧版实例，再解除 503 并恢复旧版审批。降级未完成时保持入口关闭。

旧版本不提供删除资源接口。降级不撤销应用和用户已批准的权限位，重新升级后尚有效的授权仍可使用原权限；如需永久撤回，先撤销对应授权或停用应用。

**仅回滚应用版本时**，保留数据库迁移。在旧实例接流量前，将 `GET /GachaLog/Delete` 和 `POST /GachaLog/Upload` 路由到能访问两处备份的新版实例。如果无法保留新版实例，在入口对这两个接口返回 HTTP 503，直到新版重新接管。旧版只删除旧存储，也只用旧存储计算每个通行证的五 UID 上限。

**需要回滚数据库迁移并计划恢复数据时**，安排维护窗口。维护窗口较长时，优先采用保留数据库迁移的应用回滚。

1. 在拍摄快照前停止应用和后台任务对待备份数据的写入，包括第三方上传、旧客户端上传、祈愿删除、账号注销和授权管理。确认入口已拒绝新写入，并等到在途写入结束。
2. 对应用登记、授权、令牌及第三方祈愿备份表做一致性备份，再执行数据库回滚。回滚对应迁移会删除这些表。
3. 从备份开始到恢复完成，保持相关写入暂停。重新升级后先恢复表数据，确认新版能同时读取、删除两处备份，并按两处备份计算上传配额，再恢复写入流量。
