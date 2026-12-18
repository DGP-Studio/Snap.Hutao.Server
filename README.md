# Snap.Hutao.Server
胡桃的服务端

## 部署

- 应用需要 .NET 11；Dockerfile 使用 .NET 11 SDK 和 ASP.NET 运行时。
- MySQL 使用 Microting.EntityFrameworkCore.MySql 11。该提供程序的迁移锁名称包含数据库名；MySQL 数据库名超过 45 个字符时，自动迁移可能因锁名称超过 64 个字符而失败。升级前请检查数据库名并备份数据库。

## 深渊记录云备份

原生桌面客户端可通过 `/AbyssBackup` 私下备份深境螺旋、幻想真境剧诗和幽境危战。三个玩法共用 5 个 UID 名额，独立于祈愿备份。上传和删除沿用祈愿云权益或持证开发者资格，到期仍可下载。上线前依次应用 `AddAbyssBackups` 和 `AddAbyssCreateRevisions` 迁移。新增期次时需沿用读取档案时的 `CreateRevision`，避免重试恢复已删除记录。接口示例、并发处理、数据字典、测试和回滚见[桌面接入文档](docs/abyss-backup.md)。

## 胡桃云网站部署

- 在 `src/Snap.Hutao.Server` 执行 `docker compose up -d --build`。Docker 编译 Next.js 静态产物，现有 ASP.NET 容器同源提供网站、API 和 Swagger。
- Compose 通过 `.env` 注入运行时配置，Data Protection 密钥保存在 `hutao-web-keys` 卷。Docker 构建会排除本地 `appsettings*.json` 和 `.env*`。自管部署可通过 `App__WebPortal__DataProtectionKeyPath` 指定持久化密钥目录。多个实例共享密钥与 Redis。
- 从 [`.env.example`](src/Snap.Hutao.Server/.env.example) 创建部署目录中的 `.env`，仅授权部署账户读取。ASP.NET Core 通过默认配置提供程序读取容器环境变量。JSON 配置层级用双下划线连接，例如 `ConnectionStrings__PrimaryMysql8`，数组从 `0` 开始编号，例如 `App__Discord__OwnerIds__0`。升级使用本地 `appsettings.json` 的旧部署前，请迁移所需配置并保留现有环境变量的覆盖值。
- 修改 `.env` 后，执行 `docker compose config --quiet` 验证语法，再执行 `docker compose up -d --no-deps --no-build --force-recreate homa-server` 使配置生效。含有美元符号、反斜杠或换行的值请按 Compose 的 `env_file` 语法引用，并检查实际解析结果，避免把配置值写入日志。
- 网站要求 HTTPS。由反向代理终止 TLS 时，以 `App__WebPortal__TrustedProxies__0` 等配置入口 IP 或 CIDR，入口覆盖 `X-Forwarded-Proto` 和 `X-Real-IP`。GitHub 网页登录复用同一站点的 `/OAuth/Callback/GitHub` 回调。
- 已审核的第三方桌面应用可通过系统浏览器登录，在本机接收一次性授权码，并按用户授权同步祈愿记录。接入、部署和可运行示例见 [桌面授权接入文档](docs/desktop-authorization.md)。
- 网页会话及 GitHub、Discord 授权挑战复用 `App__RedisAddress` 的 Redis DB 15，要求 Redis 6.2 或以上版本。设置 `App__GachaWebExport__Enabled=true` 开启登录后的祈愿记录查看及 UIGF 下载。旧邮箱验证码导出及开发者许可通知使用 SMTP。
- 维护者可在侧栏的「维护者工具」中打开「系统设置」，配置 Site Key、Secret Key、允许域名和总开关。验证覆盖网页密码登录、网页注册和找回密码发码以及旧匿名提交。登录后的账号功能使用会话与 CSRF。部署时应用 `AddTurnstileSettings` 迁移，并保留 Data Protection 密钥卷。
- 尚未保存后台策略的部署默认开启 Turnstile。首次安装可先注入 Widget 配置，或显式设置 `App__Turnstile__Enabled=false` 后登录后台配置。后台保存的开关优先于部署默认值。
- 默认使用 Node 24 构建。部署环境可设置 `HUTAO_FRONTEND_NODE_IMAGE`，从可访问的镜像源选择兼容的 Node 镜像。

## 网页开发与测试

- 在 `src/Snap.Hutao.Server/frontend` 执行 `npm ci`、`npm run translations`、`npm run lint`、`npm run typecheck` 和 `npm run build`。中英文文案保存在 `messages`，仓库根目录提供 `crowdin.yml`。
- 前端构建后，在测试项目的 `browser` 目录执行 `npm ci`、`npx playwright install chromium` 和 `npm test`。测试在 Chromium 中运行并模拟网站 API 与 Turnstile，截图保存到 `output/playwright`。
- 发布前在隔离 HTTPS 站点，用测试 GitHub App、Discord OAuth 应用、Turnstile 和邮件配置完成网页注册、登录、个人中心、找回密码、许可申请、兑换、导出以及胡桃客户端重新导入。

## 网页注册

- 首页和注册页的 GitHub 按钮共用 `POST /api/web/auth/github`，接受站内 ReturnTo。GitHub 已绑定时按身份直接登录，即使主邮箱改变也不变更归属。首次使用时读取 GitHub 已验证、可收信的主邮箱。GitHub App 须授予 Email addresses 读取权限，经典 OAuth App 可设置 `App__Github__RequestEmailScope=true` 请求 `user:email`。首次授权不显式请求邮箱权限；经典 OAuth 模式下仅在发现未绑定身份时再次授权，同一浏览器须继续使用同一 GitHub 身份。
- 主邮箱未对应通行证且网页建号已开启时，创建已验证邮箱的通行证并绑定 GitHub，沿用首次注册权益。同邮箱已有通行证时，网页提示输入原密码。GET `/api/web/auth/github/link` 获取待绑定账号，POST 到同一路径提交 RequestId、Password 和启用时的 web_login TurnstileToken。确认限发起浏览器、十分钟内有效。待确认的绑定数据通过共享 Data Protection 密钥保护后存入 Redis。无法使用原密码时，使用现有登录方式或先找回密码；已绑定其他 GitHub 的账号请到个人中心管理。要将 GitHub 从 A 换到 B，先在 A 解绑，再登录 B 主动绑定。
- 邮箱密码注册仍使用 `POST /api/web/auth/register/code`（Email、Locale、启用时的 web_register TurnstileToken）和 `POST /api/web/auth/register/password`（Email、Password、含 RequestId 和 Code 的 Verification）。所有写操作需要网页 CSRF。两种方式都建立 Cookie 会话并返回原目标；第三方应用仍需用户单独确认授权。
- 维护者在「系统设置」分别管理 Turnstile 和 GitHub 网页建号。应用 `AddWebGithubSettings` 迁移并升级所有实例后再保存。首次继承 `App__Github__RegistrationEnabled`，默认关闭；保存后网页使用数据库设置。关闭操作会等待已通过策略检查的建号事务结束，成功后不再允许网页 GitHub 建号。桌面注册协议和配置不变。回滚该迁移会删除网页开关覆盖值；再次升级将继承部署值。回滚前备份设置。禁止记录注册请求正文或 OAuth 回调查询参数。

## Discord 网页登录与注册

1. 在 [Discord Developer Portal](https://discord.com/developers/applications) 的应用 OAuth2 设置中登记完整回调地址。正式站点使用 `https://homa.snapgenshin.cn/OAuth/Callback/Discord`，隔离测试使用对应 HTTPS 测试站点的相同路径。授权和换码使用的地址必须与登记值一致。
2. 按 `.env.example` 注入 `App__DiscordOAuth__ClientId`、`App__DiscordOAuth__ClientSecret` 和 `App__DiscordOAuth__RedirectUri`。凭据只保存在服务端，与 Discord Bot 的 Token 分开。回调查询串和换码正文不得写入代理日志或遥测。未配置时隐藏 Discord 登录和发起绑定入口，已有绑定仍可管理。
3. 先应用 `AddWebDiscordSettings` 迁移并升级全部实例，再配置入口流量。网页建号初始继承 `App__DiscordOAuth__RegistrationEnabled`，默认关闭。维护者在「系统设置」保存后使用数据库开关。关闭建号会等待已经通过检查的事务结束，保留已绑定账号登录、个人中心绑定和同邮箱密码确认。
4. 上线前在隔离 HTTPS 站点用测试应用完成登录、取消、已验证邮箱建号、同邮箱密码确认和绑定解绑。确认第三方应用登录后返回原授权页并仍须本人确认，再按需开放正式站点建号。

网页通过 `GET /api/web/auth/providers` 查询可用方式，`POST /api/web/auth/discord` 提交站内 `ReturnTo`，浏览器打开返回的 `url`。按 [Discord OAuth2](https://docs.discord.com/developers/topics/oauth2) 请求 `identify email`，回调验证 `iss`、一次性浏览器挑战和 PKCE。每次登录、建号或主动绑定均检查 [当前用户资料](https://docs.discord.com/developers/resources/user) 的 `email` 和 `verified=true`。不保存 Discord 访问或刷新令牌，不要求加入服务器。

- 已绑定身份按 Discord 用户 ID 登录。更名后同步用户名，更换 Discord 邮箱不会修改通行证。未绑定且没有同邮箱账号时，允许建号才会创建邮箱已验证的通行证并发放首次注册权益。
- 已有同邮箱通行证时，`/discord-link/` 通过 `GET /api/web/auth/discord/link` 读取待确认邮箱、Discord 用户名和请求标识。十分钟内在同一浏览器向同一接口 POST `RequestId`、`Password` 及启用时的 `web_login` 验证令牌。无密码或已有其他 Discord 绑定时，须先使用已有登录方式或找回密码，进入个人中心管理绑定。
- 个人中心使用 `POST /api/web/auth/discord/bind` 和 `DELETE /api/web/account/profile/discord/{bindingId}`。主动绑定要求同一网页会话，允许邮箱不同，保留通行证原邮箱及验证状态。每个通行证可同时绑定一个 Discord 和一个 GitHub。解绑任一身份前须已设置密码。原生桌面接口和授权给第三方的 `profile` 数据范围不变。
- 回滚前关闭新建账号，停止发起 Discord 登录和绑定。让新版继续处理回调及同邮箱确认，等最后一份挑战及其后续确认过期（各十分钟）或处理完毕。提前告知只使用 Discord 的用户设置密码或通过当前通行证邮箱找回密码。保留绑定数据，降级迁移只会删除 Discord 开关覆盖值，先备份此值。重新升级后核对开关再恢复入口。
- 如 MySQL 已执行建表或删表，但 `AddWebDiscordSettings` 的迁移历史尚未更新，重新执行原升级或降级命令即可。升级只补建缺失的表和初始行，保留已保存的开关及修订号。降级允许表已经删除。

### C# 调用方迁移（Breaking Change）

直接引用服务端程序集或自行实现 `IWebPortalStore` 的项目需要更新源码并重新编译。现有 GitHub HTTP 路由、请求字段及 Redis 中的在途授权挑战保持兼容。

| 原有 C# 类型或成员 | 迁移方式 |
| --- | --- |
| `WebGithubPasswordLink`、`WebGithubChallenge` | 改用 `WebOAuthPasswordLink`、`WebOAuthChallenge`。挑战的 `PasswordLink` 类型随之改变。 |
| `WebGithubLogin`、`WebGithubLinkConfirmation`、`WebGithubSettingsUpdate` | 分别改用 `WebOAuthLogin`、`WebOAuthLinkConfirmation`、`WebOAuthSettingsUpdate`。 |
| `GithubService.AuthenticateWebAsync(string code, string verifier, string? expectedNodeId)` | 返回类型改为 `Task<(HutaoUser? User, WebOAuthPasswordLink? Link, string? Error, string? RequestEmailFor)>`。 |
| `GithubService.CompletePasswordLinkAsync` | 绑定提交已移入内部服务 `WebOAuthAccounts`。外部调用方应通过 `POST /api/web/auth/github/link` 完成密码确认。 |
| `WebPortalSignIn.IsWebState` | 改用 `IsGithubWebState(string? state)` 判断 GitHub 网页挑战。 |
| `WebPortalSignIn.StartGithubAsync`、`StartGithubBindingAsync`、`CompleteGithubAsync` | 分别改用 `StartOAuthAsync`、`StartBindingAsync`、`CompleteOAuthAsync`，在 `HttpContext` 后新增 `OAuthProviderKind kind` 参数，原 GitHub 调用传 `OAuthProviderKind.Github`。 |

自定义存储应将 `StoreGithubChallengeAsync`、`ReadGithubChallengeAsync`、`ConsumeGithubChallengeAsync` 改为以下 OAuth 方法，并更新两项限流方法。保留按浏览器关联和原子单次消费的语义。

```csharp
Task StoreOAuthChallengeAsync(string state, string browserSecret, WebOAuthChallenge challenge);
Task<WebOAuthChallenge?> ReadOAuthChallengeAsync(string state, string browserSecret);
Task<WebOAuthChallenge?> ConsumeOAuthChallengeAsync(string state, string browserSecret);
Task<bool> IsIpRateLimitedAsync(string ip, string scope);
Task<bool> IsAccountRateLimitedAsync(string normalizedUserName, string scope);
```

原 IP 限流参数 `github=true` 对应 `github`，`false` 对应 `password`。Discord 授权发起使用 `discord`。普通密码登录与 GitHub 密码确认沿用 `password`，Discord 密码确认的 IP 与账号计数均使用独立的 `discord-link`。每个范围内每 IP 每分钟最多 30 次，密码检查每账号每 15 分钟最多 15 次。

## 个人中心与找回密码

- 登录后在「个人中心」查看当前登录邮箱、验证状态、密码、GitHub 和 Discord 绑定。历史账号缺少当前邮箱的验证记录时可继续登录和使用服务。可通过验证码验证当前邮箱。已设置密码的用户通过原密码更新密码，仅使用第三方登录的用户可通过邮箱验证码首次设置密码。
- 未绑定 GitHub 的用户可在「个人中心」发起绑定。授权过程沿用现有 `/OAuth/Callback/GitHub` 地址，须在发起绑定的浏览器会话完成。
- 已绑定的用户可从个人中心打开 GitHub 资料页。网页和桌面端均支持解绑 GitHub，须先设置通行证密码。
- 自助换绑须验证当前邮箱和新邮箱。无法访问当前邮箱的普通账号可联系维护者协助恢复。换绑保留原通行证 ID、数据、权益和第三方登录绑定。
- 首页「忘记密码」通过当前登录邮箱收取验证码。网页和新服务端的旧版桌面接口均保留第三方登录绑定。更换邮箱或密码后，原网页会话失效，原桌面刷新令牌撤销，已发出的访问令牌按原有效期失效。
- 网页验证码复用 SMTP 和 Redis DB 15，有效期 10 分钟，重发间隔 60 秒。匿名找回密码发码使用 Turnstile 的 `web_password_reset` action。注册和未注册地址的发码结果一致。此功能无需新增数据库迁移。升级全部实例后，旧版桌面接口的找回行为才会统一保留 GitHub 绑定。

## 开发者平台

- 登录胡桃通行证后，从侧栏「开发者」提交许可申请。平台显示当前审核状态和拒绝原因。提交成功后通过 SMTP 通知 `App__Smtp__DiagnosticEmailAddress`，邮件链接指向 `https://homa.snapgenshin.cn/account/maintenance/developer-licenses/`。维护者登录后在队列审批，批准结果另行通知申请者。
- 已持证开发者可申请桌面应用，同一账号最多同时保留五份待审申请。获批后可在平台查看 Client ID 和停用自己的应用。维护者在「桌面应用」审核申请、登记应用或停用应用。撤销开发者许可会关闭其待审申请，已批准应用继续运行。
- 升级时备份数据库，暂停许可和桌面应用的写操作并移出旧实例。应用 `AddDeveloperPlatform` 后再让所有新实例接流量。历史待审记录进入新队列，旧表中同账号的重复待审记录仅保留最新一份待审，其余记录进入历史。
- 维护者可为启用且无归属的应用[关联持证开发者](docs/desktop-authorization.md#关联已有应用与申请新增权限)。关联后，开发者可申请新增权限、查看接入指南、停用应用。操作会记入用户管理历史。
- 先应用 `AddDesktopOwnerRevision` 迁移，升级全部写入实例及管理页后再开放 `PUT /api/web/maintenance/desktop-applications/{clientId}/owner`。该接口需要携带列表返回的归属修订号，旧版页面需刷新后重新确认。迁移中断后可重试，已生成的修订号会保留。回滚前关闭此入口并等待在途关联完成，切回旧版后才能降级迁移。降级会删除归属修订号，保留已关联应用及其所有者。重新升级后请刷新页面核对归属。
- 旧匿名申请接口 `POST /Accession/ApplyOpenSourceLicense` 返回 HTTP 410 与开发者平台地址。旧邮件审批地址只跳转到维护者队列。入口应避免记录这些旧链接的查询参数。
- 回滚前暂停许可、应用和开发者身份写入，等待在途请求完成并备份申请与登记数据。回滚 `AddDeveloperPlatform` 会移除新申请字段和桌面应用申请及所有权记录，已登记应用和授权沿用原 Client ID。入口应继续拦截旧匿名申请和旧邮件审批两个路由；回滚会恢复旧版控制器。需要恢复完整审批记录时，在重新升级并恢复备份后再开放写入。

## 后台用户管理

- 维护者可在「维护者工具 → 用户管理」分页查询通行证，按 ID、邮箱、维护者身份、开发者身份和云权益状态筛选。用户详情显示维护者身份、权益到期时间及 GitHub、Discord 绑定状态。身份写操作仅支持授予和撤销持证开发者。
- 维护者可在用户详情发放单人权益，或在「维护者工具 → 用户活动」向当前所有通行证发放权益。可选祈愿备份或下载加速，按整数天计。已开通的权益从到期时间续期，未开通或已过期的权益从发放时间起算。全体发放需确认并返回实际人数。
- 普通账号无法使用旧邮箱时，维护者通过支持渠道确认归属，记录原因或工单编号，再发起恢复。验证邮件发送到新邮箱，链接有效期为 30 分钟。收件人在确认页提交后才会换绑。重发会替换原凭证，邮件发送失败时可从账号详情重试。
- 邮件复用 SMTP。反向代理应保留用户访问的站点 Host，使验证链接返回同一 HTTPS 站点。避免记录用户管理和邮箱恢复 API 的请求正文。发布前用隔离 SMTP 收件箱验证新邮箱确认及旧邮箱通知。
- 部署时应用 `AddWebAccountManagement` 迁移。回滚该迁移前备份操作记录并暂停邮箱恢复，回滚会删除恢复请求和操作记录。已完成的邮箱与身份变更随账号数据保留。
- 权益发放依赖 `AddBenefitGrants` 迁移。维护者可以在相应入口查看本人最近的发放记录。降级保留 `benefit_grants` 表及发放记录，重新升级后仍可识别原操作。请在数据库备份中一同保留账号数据和发放记录。
