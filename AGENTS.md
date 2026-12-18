# Snap.Hutao.Server – Agent Handbook

欢迎来到 Snap.Hutao.Server 仓库。本指南面向未来的 AI Agent，帮助快速了解项目背景、目录结构、开发流程以及常见注意事项。

## 仓库概览
- **项目类型**：ASP.NET MVC Web API，配合 Quartz 任务、EF Core、Redis、Sentry等组件。
- **主要目标**：为胡桃客户端及相关服务提供后端 API，并通过 Docker 打包胡桃云 Next.js 网站。
- **代码风格**：启用 StyleCop Analyzers，自带 `stylecop.json`；所有 C# 源文件都包含版权头部注释。

## 目录速览
```
/ (仓库根目录)
├── src/                 解决方案与部署脚本
│   └── Snap.Hutao.Server/
│       ├── Snap.Hutao.Server.sln  主解决方案
│       ├── Dockerfile, docker-compose.yml, run.sh 等部署资产
│       ├── Snap.Hutao.Server/     Web API 项目
│       └── Snap.Hutao.Server.Tests/  xUnit 测试
├── README.md
└── LICENSE
```
进入子目录前，请先检查是否存在额外的 `AGENTS.md`，遵循就近原则：越靠近文件的说明优先级越高。

## 项目结构与开发

- 应用与测试项目当前均面向 `net11.0`，MySQL 使用 Microting 维护的 Pomelo 分支；部署镜像和 SDK 版本见 `src/Snap.Hutao.Server/Dockerfile`。不要为了本地环境擅自更改目标框架或语言版本。
- Microting 11 的迁移锁名称包含数据库名；MySQL 数据库名超过 45 个字符时可能超出锁名称的 64 字符限制，导致自动迁移失败。
- 应用入口、依赖注入、认证、Swagger 和中间件配置在 `Snap.Hutao.Server/Program.cs`；共享命名空间在 `GlobalUsing.cs`。
- 接口位于 `Controller/`，业务逻辑位于 `Service/`，数据库上下文和实体位于 `Model/`，配置类型位于 `Option/`，定时任务位于 `Job/`，静态页面位于 `wwwroot/`。公共基础设施和扩展分别位于 `Core/`、`Extension/`。
- 从仓库根目录依次运行 `dotnet restore src/Snap.Hutao.Server/Snap.Hutao.Server.sln`、`dotnet build src/Snap.Hutao.Server/Snap.Hutao.Server.sln -c Debug` 和 `dotnet test src/Snap.Hutao.Server/Snap.Hutao.Server.Tests/Snap.Hutao.Server.Tests.csproj`。针对变更补充或更新测试；完整应用启动和集成测试需要隔离的外部服务及配置，禁止使用生产凭据或数据库。
- 代码风格以 `src/Snap.Hutao.Server/.editorconfig`、项目中的 `stylecop.json` 和周边代码为准。C# 文件使用 CRLF；不要改变无关文件的换行或编码。

## C# 约定

- 新增或修改类型时，成员依次排列为字段、构造函数、析构函数、嵌套委托、事件、嵌套枚举、嵌套接口、属性、索引器、转换运算符、其他运算符、方法、嵌套结构体和嵌套类。同一类成员按 `public`、`internal`、`protected internal`、`protected`、`private protected`、`private` 排序；同一可访问性内按 `const`、`static readonly`、`readonly`、普通成员排序。在不违反上述顺序时将相关成员放在一起。
- 遵循现有 API、序列化和依赖注入要求决定类型可访问性；不要照搬桌面客户端的 XAML 或类型可见性规则。优先每个文件一个顶层类型；新增记录类型优先使用显式属性和对象初始化器，而非位置参数。修改已有公开契约时保持兼容性，必要的破坏性变更须明确说明。
- 方法、构造函数和运算符使用块体；属性访问器可使用简洁的表达式形式。`using` 语句使用大括号，单行 `using` 声明除外。避免无意义的微型抽象。
- 优先复用现有服务和运行库能力。不可变且频繁查找的集合可考虑 `FrozenSet` 或 `FrozenDictionary`。结构体通过接口传参会装箱，应结合调用场景选择类型。
- 注意事件订阅和闭包的生命周期，避免内存泄漏；尽量减少捕获，必要时使用接受状态参数的重载。异步 I/O 不要阻塞线程；实际类型同时实现 `IDisposable` 和 `IAsyncDisposable` 时，优先使用同步释放。
- 不区分大小写的比较优先使用 `StringComparison.OrdinalIgnoreCase`；非 `const` 字符串需要空值时优先使用 `string.Empty`。处理请求、认证、数据库和网络错误时遵循现有模式，不记录令牌、验证码、密钥或敏感正文。
- 如果环境提供 `ilspycmd-find-implementation` 技能，可在不确定外部 C# 符号行为时使用它；换行规范化工具仅在可用且需要时使用，遵守仓库的 `.editorconfig`。

## 文本编码

使用 Windows PowerShell 读取或写入包含非 ASCII 字符的文件时显式指定 UTF-8，例如 `Get-Content -Raw -Encoding UTF8 <path>`；解析 XML 时同样先用 UTF-8 读取。写入时指定预期编码，避免错误转码。

## 控制器接口文档规范
- 所有公开的控制器动作（HTTP 接口函数）必须使用 `[SwaggerOperation]` 特性提供 `Summary` 与 `Description`，描述应指导对接方完成调用。
- 当使用 `[SwaggerOperation]` 提供文档时，避免额外编写会与之重复的 XML 注释；仅在无法通过特性表达时再补充其他注释。
- `Description` 推荐使用多行原始字符串并包含：
  - 请求体或查询参数中需要关注的字段列表。
  - 调用方的注意事项，但不得泄露内部实现细节（例如加密方式、数据库结构等）。
- 说明文字应保持简洁、面向调用方，避免暴露内部实现。

## 编码与提交守则
- 如果子目录存在 `AGENTS.md`，先阅读并遵守其中的说明。
- 不得移除或修改现有版权头部注释。
- PR/提交信息需清晰描述改动目的；若引入 Breaking Change，需在说明中明确指出并更新相关文档。

如需在仓库任意位置新增说明，请补充或更新对应 `AGENTS.md`，确保后续 Agent 能快速接手。祝开发顺利！

## 胡桃云网站与会话

- 前端位于 `src/Snap.Hutao.Server/frontend`，使用 Next.js 静态导出与 shadcn/ui。浏览器首选语言以 `zh-` 开头（包括 `zh-TW`）时使用当前简体中文目录，否则使用英语；用户手动切换语言后优先使用并保存 `hutao-locale` 浏览器偏好，没有手动偏好时跟随浏览器语言变化。不使用语言前缀 URI。旧语言前缀路径兼容跳转到无前缀页面，旧 HTML 书签由 ASP.NET 跳转。Docker 构建复制完整 `out`，包括客户端导航数据。
- `/api/web` 使用同源浏览器 Cookie 与 Redis 会话，支持胡桃通行证密码、GitHub 和 Discord 登录。GitHub 复用既有回调，网页状态包含一次性校验、PKCE 和浏览器关联 Cookie。桌面应用继续使用 Bearer。
- 写操作验证 `X-Hutao-CSRF`，登录后重新获取表单令牌。账号由服务端会话确定。Cookie 会话有效期 8 小时，退出后立即撤销。UA 维护权限在每次请求时重新检查。
- 新增界面文案时保持 `messages/zh-CN.json` 与 `messages/en.json` 的键与 ICU 参数一致。运行翻译校验、lint、类型检查、静态构建与 `browser/portal.cjs`。HTTPS 和 Redis 配置见 README。

### 前端信息层级与文案

- 让布局、分组、图标、控件状态和操作名称解释直观功能；不要为明显的开关、按钮或导航重复添加辅助说明。
- 只在说明会影响用户决定或操作时保留文案，例如资格条件、权限限制、重要后果、不可逆操作，以及必要的错误恢复指引。
- 同一功能不要在标题、按钮和说明文字中重复表达。首页用简短主文案建立服务定位，用清晰入口覆盖账号用户、开源开发者与管理员；具体资格或登录限制放在相关操作旁说明。
- 修改界面时检查中英文文案是否都准确、简洁；不能为了追求短而删除必要的条件与恢复信息。

## 开发者平台

- `/account/developer-license/` 使用 `/api/web/account/developer-license`，提交称呼、GitHub 用户名、项目地址、项目身份及三项声明。已绑定的 GitHub 用户名只用于可修改的预填。每个通行证至多一份待审申请，拒绝后可再次申请。申请入库后向 `App__Smtp__DiagnosticEmailAddress` 发送审核提醒，链接指向 `https://homa.snapgenshin.cn/account/maintenance/developer-licenses/`。维护者登录后台审批，批准邮件在数据库提交后发送。邮件投递失败时保留已提交的状态。
- 有许可的开发者使用 `/api/web/account/developer-applications` 提交和查看自己的应用，按 Client ID 停用已获批应用。已有启用的获批应用时，申请表默认折叠。获批应用卡片内的接入指南按当前应用展示授权、换码、资源和续期的请求示例。修改接口契约时同步指南和接入文档。同一账号最多同时保留五份待审申请。重试同一提交时复用 SubmissionId，即使已达待审上限仍可确认原请求。维护者后台分别分页查询待审和已处理的申请，批准时在同一事务创建正式应用；待审记录还没有 Client ID。个人中心的 `/api/web/account/desktop-applications` 仍用于管理当前账号授予第三方的授权。
- 维护者通过 `PUT /api/web/maintenance/desktop-applications/{clientId}/owner` 将当前无归属的启用应用关联给持证开发者。维护者列表仅在应用可关联时返回 ownerRevision。确认时提交 UserId、UserName 和打开确认框时的 OwnerRevision，禁止自动替换修订号重试。关联复用已批准的 ApplicationId 归属记录，在同一事务内更新应用上的 OwnerRevision 并写入 desktopOwnerAssigned 审计，不创建应用或修改已有授权。账号注销时归属记录级联删除，应用上的修订号必须保留。部署及回滚 AddDesktopOwnerRevision 见 README。关联与后台停用都先锁账号、再锁应用，首次普通查询放在加锁后。后台停用若发现归属已变，在新事务中按最新归属重试。
- 「我的应用」按 Client ID 归并扩权记录，当前权限用原登记的 currentScope，待审与历史用各次增量 scope。维护者审核仍逐项提交 DisplayedScope。回归见 `WebPortalHttpTests.DesktopOwnership.cs`、`DesktopAuthorizationLimitsAccessAndRevokesCredentialsImmediately` 和 `node portal.cjs --developer-platform`。
- `AddDeveloperPlatform` 将旧申请迁入新审批队列并移除邮件审批凭证。旧匿名 POST 返回 HTTP 410，旧批准 GET 跳转维护者队列。升级和回滚见 [部署说明](README.md#开发者平台)。本地隔离测试可以运行 `DeveloperPlatformMigrationTests` 和 `WebPortalHttpTests`，构建静态站点后可运行 `node portal.cjs --developer-platform`。

## 第三方桌面授权

- `/api/desktop-auth` 提供系统浏览器授权、PKCE S256 换码、刷新和限权资源访问。登记支持 HTTP 环回和应用自定义协议。HTTP 环回保存时省略端口，发起授权时须提供当次端口并匹配环回 IP 和路径。自定义协议保存完整 URI，授权和换码须逐字匹配。确认或取消后，浏览器提供「返回应用」链接交由系统打开。授权页复用密码、GitHub 和 Discord 网页登录。浏览器凭据和授权码均短期有效，访问与刷新令牌通过 HTTPS 兑换。
- 维护者在 `/account/maintenance/desktop-applications/` 登记和停用应用。个人中心可撤销当前账号的应用授权。第三方凭据使用独立授权记录，每次访问检查账号凭据状态、授权状态和应用状态。撤销后拒绝后续换码、续期和访问。相关日志和 Sentry 不得包含凭据及祈愿正文。
- 回滚应用版本并保留第三方祈愿备份时，让能访问两处备份的实例处理 `GET /GachaLog/Delete` 和 `POST /GachaLog/Upload`，否则在入口对这两个接口返回 HTTP 503。若要回滚数据库迁移后再从快照恢复，在拍摄快照前停止相关写入并等待在途请求结束，恢复完成后才放开写入。细节见 [接入文档](docs/desktop-authorization.md#回滚)。
- 原 Client ID 的扩权申请在登记申请表用 `TargetClientId` 标识，`ApplicationId` 仅用于原登记与所有权关联。停用应用与关闭其待审扩权申请在同一事务内完成。OAuth 删除保留共享统计排除标记。OAuth 文件导出限制为每次 25,000 条、每实例并发两份，超限可分页读取。批准只增加应用可申请的权限，用户须重新授权。混合版本期间不要开放扩权审批。保留扩权申请回滚时，开发者与维护者的停用入口均须留在能关闭待审申请的实例上，否则暂返 503。若还要降级扩权迁移，先暂停这两个入口并等在途停用请求结束，降级成功后再切到旧版恢复。恢复步骤见接入文档。
- 授权范围为 `identity`、`profile`、`gacha.read`、`gacha.upload` 和 `gacha.delete`。`profile` 只返回邮箱、邮箱验证状态与 GitHub 登录名，不返回密码状态或绑定标识。含 `profile` 的授权请求使用 `v3_` 前缀，用户和维护者批准时均须提交实际渲染的 `DisplayedScope`。旧管理页会原样回传 `ReviewedScope`，不能用它证明已展示资料权限。含 `profile` 的新应用登记以 `PendingProfileRegistration` 入库，网页仍显示 `pending`，计入待审上限且撤销开发者身份时一并关闭。此权限的授权码和刷新令牌使用独立哈希前缀，防止旧实例消费。回滚前按接入文档处理待审申请、待确认授权和令牌入口。OAuth 导出复用 UIGF 服务，上传资格查询使用上传权限；删除需要独立删除权限及有效权益，按当前通行证和单个 UID 清理两种来源，继续校验归属和上传权益。第三方上传使用 `desktop_gacha_items`，按通行证、UID 与记录 ID 隔离。同一通行证的备份读取合并来源并优先选择旧客户端记录。共享统计和旧客户端上传游标独立于第三方备份。修改协议时同步 [接入文档](docs/desktop-authorization.md) 和 `samples/DesktopAuthorization`。设置隔离 MySQL 与 Redis 运行 `DesktopAuthorizationLimitsAccessAndRevokesCredentialsImmediately`，构建静态站点后可用 `node portal.cjs --desktop-auth` 验证浏览器交互。

## 三种深渊玩法的私人备份

- `AddAbyssCreateRevisions` 保留通行证最近一次删除后的新建版本。删除与更新 `CreateRevision` 必须在同一账号锁、同一事务内完成。客户端重试需保留原始版本，遇到 `CreateRevisionChanged` 时须重新取得用户的新建决定。
- 原生 Bearer 接口 `/AbyssBackup` 与公共统计、旧上传奖励、祈愿备份名额及第三方授权独立。详见[接入文档与数据字典](docs/abyss-backup.md)。读写按通行证 ID 隔离，写事务先锁账号再检查权益、5 个 UID 名额及对应范围的版本。只删除整个 UID 才释放名额。
- `abyss_battle_avatars` 按战斗和位置保存成员。剧诗的卡片、等级效果定义只在本期复用。已知字段映射到关系列，扩展表仅容纳未知字段。改动映射时同步摘要、恢复、文档和三种玩法的测试。保留旧时间格式兼容性、剧诗重复幕号和两套统计、幽境单人与联机模式。
- 运行 `AbyssBackupTests`、`ClientUserAgentHttpTests` 和隔离 MySQL 迁移测试。可选本机只读源库验证见 `AbyssArchiveCompatibilityTests`。不得提交个人数据库、真实样本、连接配置或包含战绩正文的日志。

## 云端祈愿记录网页查看与导出

- 账号区「祈愿记录」沿用 `/account/gacha-export/` 和现有网页导出开关。前端按 UID 读取同源 `GET /api/web/account/gacha-records/{uid}`。接口使用会话账号校验归属，按记录 ID 降序每页最多 1,000 条，ID 和 `NextBeforeId` 使用十进制字符串。网页完成整份档案读取后再计算统计，切换档案时取消在途读取。到期账号可查看仍存档案。
- 浏览器从 Snap.Metadata Pages 的 `CHS` 或 `EN` 目录读取卡池、武器和用到的角色条目。IndexedDB 仅缓存公开展示字段，按 `Meta.json` 的文件版本更新，清单检查间隔为 6 小时。账号祈愿 API 响应使用 `no-store`。使用 Snap.Static.Tiny 提供角色和武器图标。历史卡池横幅只接受当前元数据使用的四个米哈游及 HoYoverse HTTPS 来源，读取旧缓存时也执行同一检查。资产提供方可看到浏览器请求的具体资源。
- 按客户端口径比较带时区偏移的记录和档期，角色池 `301`、`400` 共享保底计数，历史归档保留实际池型。元数据有缺项时保留抽数及明细，并在页面标明统计可能不完整。
- 卡池默认展示祈愿星谱，可切换为五星列表或网格，每个卡池单独保存布局偏好。`frontend/src/lib/wish-sequence.ts` 在加载当前 UID 全部 API 页后按原始十进制 ID 正序切分已存片段，`wish-sequence-view.tsx` 再按最新片段优先分页。横轴由该卡池最长已存片段统一确定，连续背景线只表示范围，三星为圆点、四星为短柱、五星为四芒星、未知星级为空心圆。鼠标只在四星位置显示悬浮窗，键盘可浏览每条记录。仅根据已知五星切分，遇到冲突 ID 时提示查看逐抽明细。云端上传与档案 API 没有保底起点或覆盖证明，两次已存五星和 ID 差值都不能证明期间没有漏抽。
- 星谱只在记录来源能够确认角色活动池完整五星区间的抽数时为数字和光晕着色。76 抽是内部色彩参考，超过 90 抽沿用末端颜色。其他卡池、未完成区间及无法验证的档案使用中性色。模拟档案由生成器单独提供已知抽数，便于预览色阶。
- 在 `frontend` 运行 `node --test scripts/wish-sequence.test.mjs` 验证切分、长 ID 和轨道坐标。在浏览器测试目录运行 `node portal.cjs --wish-sequence` 可单独验证序列交互和截图。

- 新页面位于各语言的 `/account/gacha-export/`，通过 `/api/web/account/gacha-export` 使用登录会话列出和下载当前账号的已上传原神数据。旧 HTML 地址跳转到新页面。旧 `/GachaLog/WebExport` 邮箱验证 API 继续兼容。
- Turnstile 容器不得使用 `id="turnstile"`，避免具名 DOM 属性与 SDK 冲突。登录页等待 SDK 的 onload 回调并确认 API 方法存在后渲染。
- 已注册与未注册邮箱的发送成功响应必须保持相同状态码、提示和数据结构，均返回随机请求标识及重发等待时间。未注册邮箱同样执行验证码限流，但不调用邮件服务；错误验证码的响应不得透露账号是否存在。
- 网页导出允许服务到期账号取回尚存的数据，包括被排除出统计的 UID。桌面接口 `GET /GachaLog/Entries` 与 `POST /GachaLog/Retrieve` 同样允许已登录账号读回自己的现存备份。上传仍通过 `ValidateGachaLogPermission` 检查祈愿云服务权限。
- 默认关闭导出功能，通过 `App:GachaWebExport:Enabled` 启用。登录后的导出使用当前会话。旧验证码导出保留邮箱验证、限流和 SMTP，只有 Turnstile 验证随维护者开关切换。
- `TrustedProxies` 默认空数组，可配置实际入口代理的 IP 或 CIDR。仅可信代理提供的单个 `X-Real-IP` 用于限流；入口代理必须覆盖该请求头，不能透传用户提供的值。未配置时使用连接来源 IP，代理后方的访问者会共用代理 IP 配额。
- Redis 使用现有 `App:RedisAddress`、数据库 15 与 `{gacha-web-export}:` 独立前缀。验证码有效期 10 分钟，重发间隔 60 秒，错误 5 次失效；发送限制为每邮箱每小时 5 次、每 IP 每小时 20 次，验证限制为每 IP 每分钟 10 次。邮件复用现有 SMTP 配置。
- 旧验证码 API 的独立导出会话有效期 15 分钟，通过 `X-Gacha-Export-Token` 传递。邮箱存放在 `UserName`，按 Identity 规范化用户名查询。邮箱改变或账号删除后撤销会话。
- 导出 UIGF v4.1，与当前客户端版本兼容；记录数字字段输出字符串，时间输出 UTC，`timezone` 为 0。选中 UID 必须全部属于已验证账号；混入其他账号 UID 时整体拒绝。每次最多选择 100 个 UID，不分页截断其记录。
- 接口响应设置 `no-store`。不得记录验证码、凭证、请求体或导出正文；Sentry 丢弃此接口组的事件和事务，并全局移除导出凭证请求头。无数据库迁移。

### 验证方式

- 运行 `dotnet test src/Snap.Hutao.Server/Snap.Hutao.Server.Tests/Snap.Hutao.Server.Tests.csproj`，默认执行 SQLite、HTTP 与服务测试。
- 设置 `HUTAO_EXPORT_TEST_REDIS` 为隔离 Redis 的连接配置，`HUTAO_EXPORT_TEST_MYSQL` 为隔离 MySQL 8 的连接字符串后执行同一命令；测试会创建并删除唯一的 `hutao_export_test_` 数据库，不得提供生产数据库服务。未设置对应变量时，集成测试显式跳过。
- 在 WSL 中运行临时 Docker 服务时，保持前台 WSL 进程直到测试结束，避免发行版空闲退出导致容器被停止。MySQL 初始化阶段的 Unix socket 可以提前响应，应使用 `mysqladmin ping -h 127.0.0.1 --protocol=tcp` 确认正式 TCP 服务就绪。
- 可额外传入 `-p:HutaoClientSourceRoot=<Snap.Hutao 客户端 src/Snap.Hutao/Snap.Hutao 的绝对路径>`，使用 .NET 11 SDK 的 C# 14 编译客户端原始 JSON 模型、转换器、版本分发及导入逻辑，运行实际客户端代码的兼容测试。仅 UI 元数据、生成构造函数、调度和仓库 IO 使用测试适配器，不修改客户端仓库。
- 先构建 `frontend`，再在测试项目的 `browser` 目录执行 `npm ci`、`npx playwright install chromium` 和 `npm test`。测试模拟本站 API 和 Turnstile，截图写入 `output/playwright`。
- 可设置 `HUTAO_PORTAL_TEST_OUT` 指向容器镜像导出的 `/app/wwwroot` 内容。在 Windows 上验证客户端导航时使用该目录，Next 静态导出在 Windows 上可能将原本以点分隔的导航文件名写成目录。
- 上线前通过隔离的 HTTPS 环境验证 GitHub、Turnstile、邮件审批和导出文件的胡桃客户端重新导入。

## 网页统一 Turnstile

- 网页密码登录及原维护者登录入口使用 `web_login` Turnstile action。网页 GitHub OAuth 发起不要求 Turnstile，仍执行 IP 限流并绑定一次性状态、PKCE 和浏览器 Cookie。旧匿名兑换和验证码导出继续验证各自的 action。
- 维护者通过各语言后台的 `/account/maintenance/settings/` 设置验证开关、Site Key、Secret Key 和允许域名。设置保存在 MySQL，写入需要 CSRF 与当前修订号。密钥须来自同一 Cloudflare Widget，Secret Key 使用 Data Protection 加密保存，读取接口仅显示是否已配置。允许域名需精确匹配浏览器访问域名。
- `AddTurnstileSettings` 初始化为继承部署配置。首次保存后台策略前，`App:Turnstile:Enabled` 默认开启，可显式设置为 false 启动尚未配置 Widget 的网站。后台策略保存后立即生效。Widget 字段优先使用整组 `App:Turnstile`，整组未配置时兼容 `App:GachaWebExport`。Secret Key 留空时保留当前有效值。保留并备份持久化 Data Protection 密钥。
- Turnstile 使用 `appearance: interaction-only`。启用时保留至少 65px 高度，交互时让出状态行给组件，容器不足 300px 时切换为紧凑模式。超时由 SDK 自动刷新，重新交互时清除旧错误。失败时在同一行提供重试，密码登录等待有效令牌，第三方登录仍可用。用 `node portal.cjs --login` 单独验证布局、超时与重试。
- `GET /Turnstile/Config` 无需登录，返回 `Required`、组件可用状态 `Enabled` 和公开 `SiteKey`。只有明确关闭时 `Required` 为 false；缺失或无法读取配置时保持要求验证。`/GachaLog/WebExport/Config` 的 `Enabled` 表示导出服务可用，`CaptchaRequired` 表示是否需要人机验证。
- 验证开启时，服务端检查成功状态、域名及操作对应的 `web_login`、`redeem` 或 `gacha_export`。GitHub OAuth 发起不参与人机验证。超时、网络故障和缺失配置均拒绝通过。不要缓存或代理 Cloudflare 的 `api.js`。验证令牌只能使用一次，密码登录失败后刷新令牌。
- 匿名 `/Redeem/Use` 提供 username 和 code，人机验证开启时也需提供 Token。已登录桌面客户端省略 username 并携带有效 Bearer 凭证。邮箱验证码导出的 Turnstile 字段也随开关启用。修改 Turnstile 设置不会使已经发送的邮箱验证码失效。
- Sentry 丢弃导出、许可证申请、兑换接口的事件与事务，避免记录令牌。不得在服务端日志中写入令牌或密钥。
- 环境变量配置示例（填入实际值，不要将密钥写入仓库）：

  ```dotenv
  App__Turnstile__SiteKey=<Site Key>
  App__Turnstile__SecretKey=<Secret Key>
  App__Turnstile__AllowedHostnames__0=<实际网页域名>
  App__GachaWebExport__Enabled=true
  ```

- Docker Compose 通过 `env_file` 注入部署默认值。升级所有实例后再编辑后台配置。数据库回滚会删除后台保存的 Turnstile 设置，回滚前备份策略与对应的 Data Protection 密钥。
- `browser/portal.cjs` 使用模拟 API 和 SDK 验证密码及 GitHub 网页登录、令牌更新与许可申请，服务端测试覆盖旧匿名接口。

## 胡桃云桌面 User-Agent 校验

- 管理页位于各语言账号后台的 `/account/maintenance/user-agent/`，旧 HTML 地址跳转到此页面。API 位于 `/admin/user-agent/api`，使用统一网页会话，按数据库 `IsMaintainer` 授权。写操作需要 `X-Hutao-CSRF`。原 `/admin/user-agent/api/login` 和 `/antiforgery` 继续作为兼容入口。
- 初始策略只校验祈愿备份的 `GET /GachaLog/Entries`、`EndIds`、`LimitedRetrieve`、`Delete` 和 `POST /GachaLog/Retrieve`、`Upload`，预置不限版本的 `Snap Hutao` 规则。祈愿统计和其他受管接口默认关闭。升级会保留管理员已保存的规则和总开关。迁移前将运行旧版全局校验逻辑的实例移出流量，避免它们按新初始策略全局执行校验。
- 维护者可在后台单独开关每个受管接口，也可用总开关暂停全部校验。空名单只拒绝已开启校验的接口请求，后台登录与规则管理仍可恢复访问。规则和开关保存在 MySQL，同一次修改用并发令牌防止相互覆盖。崩溃上报继续使用原有 `allowed_versions`。
- 后台查询策略会返回 `revision` 和接口列表。切换总开关时向 `PUT /settings` 提交 `Enabled` 和 `Revision`。切换单个接口时向 `PUT /endpoints` 提交 `EndpointId`、`Enabled` 和 `Revision`。删除规则时通过 `DELETE /rules/{id}?revision=<revision>` 提交查看规则时的修订号。收到 HTTP 409 时重新读取策略并核对，网页会刷新并等待再次确认。
- 后台登录在反向代理后按 `App:ClientUserAgentAdmin:TrustedProxies` 信任指定的入口 IP 或 CIDR。设置示例为 `App__ClientUserAgentAdmin__TrustedProxies__0=<实际入口代理 IP 或 CIDR>`。入口必须覆盖 `X-Real-IP` 并提供单个有效客户端 IP。未配置可信入口或头值无效时使用连接来源地址。
- 规则按完整客户端名称匹配，忽略名称大小写。版本条件支持不限版本、严格大于、区间三种。区间默认包含两端，可分别切换。上下限填写标准 SemVer。旧版 Snap Hutao 的 `Snap Hutao/x.y.z.0` 按 `x.y.z` 比较。
- 可配置接口来自带 `ValidateClientUserAgent` 标记的路由，以 HTTP 方法和路由模板标识，涵盖通行证、祈愿云、CDN 授权、桌面兑换、云权益维护动作和 `POST /Record/Upload`。`/Redeem/Use` 只在已登录且省略 username 的桌面分支应用该开关。网页祈愿导出、公开兑换及 OAuth 浏览器跳转和回调沿用各自的验证。通过 UA 校验后仍须满足原有账号与权益要求。
- `/Passport/v2/LoggedInDevices`、`/Passport/v2/RevokeToken`、`/Passport/v2/RevokeAllTokens`、`/OAuth/Status` 和 `/OAuth/Unbind` 按账号鉴权，即使 UA 校验开启也能查看和处理当前账号的设备、刷新令牌或第三方登录绑定。已发出的访问令牌按原有效期失效。
- 受管请求及后台规则操作在 UA 策略表或初始行不可读时返回 HTTP 503。恢复时先核对迁移记录，再从备份恢复策略表或策略行。回滚接口开关迁移前先备份并将依赖新列的实例移出流量。回滚会保留允许规则、在回滚表保存接口选择，并暂停已按接口配置的校验。重新升级会恢复接口选择，保留升级时的规则和总开关状态。继续回滚初始迁移会删除策略表和回滚表。
- `ConfigureClientUserAgentEndpoints` 可从 MySQL 已提交表结构变更、EF 尚未更新迁移记录的状态继续执行。升级中断后重新运行迁移即可完成默认策略初始化或恢复回滚前的接口选择。回滚中断后重新执行相同的目标迁移。
- 客户端不受支持和版本不符合条件分别使用现有响应格式的 `511004`、`511005`。后台登录和管理请求从 Sentry 事件及事务过滤，不得记录密码、会话或表单令牌。
- `ClientUserAgentHttpTests` 覆盖权限撤销、CSRF、过期修订号和 UA 策略回归。`browser/portal.cjs` 验证维护者导航、接口搜索和冲突后重试。设置 `HUTAO_EXPORT_TEST_MYSQL` 可通过隔离 MySQL 8 验证 UA 策略迁移和回滚。

## 网页注册

- 登录入口与 `/register/` 共用站内目标白名单，第三方授权请求在注册后仍须用户确认。邮箱密码注册、统一 GitHub 登录的接口及部署要求见 README 的「网页注册」。
- 注册发码使用独立用途、限额及 `web_register` Turnstile action。密码与 GitHub 建号共享通行证事务，网页仅建立 Cookie 会话。未绑定的 GitHub 身份使用已验证主邮箱建号或进入同邮箱通行证密码确认。已有绑定按身份登录。网页 GitHub 建号在同一事务中对 MySQL 设置行持共享锁并提交账号，不改变桌面注册行为。注册发码使用独立队列和投递工作线程。经典 OAuth 的邮箱权限仅在确认身份未绑定后追加，二次授权须匹配首次身份。
- 使用隔离的 MySQL、Redis 运行 `WebRegistrationVerifiesMailboxCreatesSessionAndPreservesConsent`，在浏览器测试目录运行 `node portal.cjs --registration` 验证两种语言与第三方授权衔接。

## 网页 Discord OAuth

- 配置、验收和回滚见 [Discord 网页登录与注册](README.md#discord-网页登录与注册)。`App:DiscordOAuth` 与机器人配置分开。回调 `/OAuth/Callback/Discord` 仅支持网页，校验 `iss=https://discord.com`。每次登录、注册和主动绑定均须获取有效邮箱及明确的 `verified=true`。仅持久化身份和用户名，不持久化 Discord OAuth 令牌。
- `WebPortalSignIn` 和 `WebOAuthAccounts` 处理共用流程。保持 GitHub 旧挑战格式，Discord 独立使用 `discord.web.` 状态前缀、Cookie、Redis 键、限流和密码确认保护用途。每个提供方每 IP 每分钟允许发起 30 次。Discord 密码确认的 IP 和账号限流使用 `discord-link`，GitHub 密码确认和普通密码登录保留 `password`。每个范围每 IP 每分钟 30 次、每账号每 15 分钟 15 次。登录按提供方和 ID 查询，禁止同邮箱自动合并。主动绑定可使用不同的已验证邮箱，解绑须有通行证密码。保留原生桌面 GitHub 限制和第三方 `profile` 契约。
- `AddWebDiscordSettings` 独立管理网页建号，默认关闭，建号在账户事务中对策略行持共享锁。MySQL 建表或删表后中断可重试原迁移，重新升级已有表时须保留开关和修订号。C# 接口迁移见 README 的「C# 调用方迁移」。隔离 MySQL、Redis 测试覆盖见 `WebPortalHttpTests.Discord.cs` 和 `RedisWebPortalTests`。`node portal.cjs --registration` 验证两种 SSO 的同邮箱确认与桌面授权衔接，完整套件另测个人中心和维护者开关。

## 桌面 GitHub OAuth 注册

- 桌面端先按普通通行证注册流程请求 POST /Passport/v2/Verify，再向 POST /OAuth/Register 提交 Email、VerifyCode、DeviceId、Callback，可选 DeviceName、DeviceOs。Callback 使用本地 HTTP 环回 IP，如 http://127.0.0.1:<port>/oauth。客户端读取响应的 Location 并在浏览器打开；验证码通过请求体提交。GET /OAuth/Auth 继续用于登录和绑定。注册默认关闭，通过 App:Github:RegistrationEnabled 启用。
- GitHub App 需要账户级 Email addresses 读取权限。使用经典 OAuth App 时通过 App:Github:RequestEmailScope 为注册请求添加 user:email。已绑定账号登录与主动绑定无需读取邮箱。
- 首次注册要求从胡桃邮件收到的单次验证码，GitHub 已验证主邮箱必须与该胡桃验证邮箱匹配。邮箱已对应胡桃通行证时，先登录原账号并主动绑定。绑定以 GitHub 身份标识和通行证 ID 为准，注册后的通行证邮箱可以更换。仅通过 GitHub 登录的账号须先设置密码才可主动解绑。网页及桌面邮箱找回均保留 GitHub 绑定，撤销原有刷新令牌。桌面找回会按现有契约签发新凭证，已发出的访问令牌按原有效期失效。此前签发的访问令牌和已发起的绑定授权不能继续用于绑定；用户需刷新凭证或重新登录。
- GitHub 授权状态使用现有 App:OAuthStateEncryptKey，十分钟有效并绑定 PKCE。升级时已开始的旧版授权需要重新发起。OAuth 注册、发起和回调请求从 Sentry 事件和事务过滤，部署侧也应避免记录回调查询字符串。
- GitHub 网页登录发起按来源 IP 限制每 60 秒最多 30 次；回调只接受与发起浏览器关联的一次性挑战并执行 PKCE。不要添加跨用户共享的固定 token 兑换配额：匿名调用可能先耗尽全站额度，阻止其他用户登录。分布式来源仍可能增加聚合 OAuth 流量，应通过上游用量监控发现异常。
- 回滚到只支持语言前缀路径的旧版胡桃云页面前，停止新版本 GitHub 登录发起，并让新版本继续处理回调，直到所有现存挑战过期（最多十分钟）；否则旧版回调可能签发会话后把用户送到旧前端未提供的无前缀路径。
- EnsureUniqueOAuthProviderIdentity 保证每个 GitHub 账号只能绑定一个胡桃通行证，并保留标识的大小写。EnsureSingleOAuthBindingPerPassport 保证每个通行证在同一提供方只保留一个绑定；要换绑，先解除旧绑定。任一迁移遇到历史重复绑定都会保留原始数据并失败。应核对正确归属并处理重复后再重试。回滚会保留绑定数据。
- Release 启动会自动迁移。部署前分别检查同一提供方身份是否出现在多行，以及同一通行证是否已绑定该提供方的多个身份。以下查询返回的每一组都需要核实正确绑定并人工处理后再启动新版；迁移不会选择保留哪条记录。

  ```sql
  SELECT ProviderKind, CONVERT(ProviderId USING utf8mb4) COLLATE utf8mb4_bin AS IdentityKey, COUNT(*) AS LinkCount
  FROM OAuthBindIdentities GROUP BY ProviderKind, IdentityKey HAVING COUNT(*) > 1;

  SELECT ProviderKind, UserId, COUNT(*) AS LinkCount
  FROM OAuthBindIdentities GROUP BY ProviderKind, UserId HAVING COUNT(*) > 1;
  ```

- 回滚到不具备解绑保护的版本前，关闭新注册并让入口拦截发往旧实例的 /OAuth/Unbind 请求，或继续将该路由交给保留解绑保护的版本。只有核对现存无密码 GitHub 通行证均具备另一种可用凭证后，才恢复旧版的解绑路由。回滚唯一索引不会恢复解绑保护。
- GithubOAuthTests 用模拟 GitHub 响应验证授权和注册。设置 HUTAO_EXPORT_TEST_MYSQL 为隔离 MySQL 8 的连接字符串可运行 GithubOAuthMigrationTests，使用唯一的 hutao_oauth_ 数据库。真实 GitHub App 权限与客户端回调可在启用注册前验收。

## 后台用户管理

- 单人权益发放由用户详情提交，维护者工具「用户活动」位于 `/account/maintenance/user-activity/`，支持向所有当前通行证发放。两个入口使用维护者会话和 CSRF，每次为一种权益增加正整数天，从原到期时间与发放时间的较晚值起算。
- 权益更新与 `benefit_grants` 记录在同一事务提交。同一维护者重试相同请求时复用原操作 UUID。页面按维护者 ID 和发放范围保存待确认的请求，并可查询本人最近的发放记录。降级时保留发放记录，以便重新升级后识别重试。
- `/account/maintenance/users/` 使用 `/api/web/maintenance/users`。权限来自当前数据库中的 `IsMaintainer`。维护者身份可查询和筛选，属于只读数据。身份修改仅支持 `IsLicensedDeveloper`。组合筛选通过带 CSRF 的 POST 发送，避免邮箱进入 URL。
- 开发者身份授予、撤销与申请审批按用户行串行化。撤销关闭待审核应用申请并收回所有者管理权限，保留已批准应用、申请历史和独立云权益。升级所有实例后再使用身份管理。
- 普通账号邮箱恢复使用数据库中的单次凭证摘要。确认页位于 `/email-recovery/`，凭证在邮件链接的片段中，提交时放入带 CSRF 的请求体。发起和确认时检查维护者目标限制；确认还要求原账号凭证与发起时一致。恢复不改账号 ID、密码或 GitHub 绑定，生效时更新登录邮箱及安全戳、撤销刷新令牌并清除相关旧验证码。
- `account_management_audit` 记录操作人和目标 ID、时间、动作及原因。避免把邮箱全文、验证码或凭证放入日志。回滚 `AddWebAccountManagement` 会删除恢复和审计表，文档见 README。测试可用隔离 MySQL、Redis 与模拟邮件收件器。

## 个人中心与密码找回

- `/account/profile/` 是普通用户和维护者共用的个人中心。API 位于 `/api/web/account/profile`，从网页会话确定身份，所有写操作验证 CSRF。验证状态同时检查 `EmailConfirmed` 与已验证邮箱是否仍为当前登录邮箱。缺少记录仅提示验证。
- 页面通过 `POST /api/web/auth/github/bind` 发起 GitHub 绑定，复用现有 GitHub App 回调。发起须有网页会话和 CSRF，回调验证同一网页会话、一次性浏览器挑战及 PKCE，并按桌面绑定的唯一性规则写入。授权完成回个人中心。
- 个人中心返回当前账号的 GitHub 登录名和绑定记录标识。网页通过 `DELETE /api/web/account/profile/github/{bindingId}` 解除该项绑定，与桌面端共用密码保护规则。使用当前会话和 CSRF，只有已设置密码的账号才能移除绑定。
- 自助换绑必须同时校验旧邮箱和新邮箱的验证码。无密码账号可验证当前邮箱后首次设置密码。有密码的用户主动更新密码时提供当前密码。成功换绑或改密会更新安全戳、撤销旧刷新令牌并要求网页重新登录。
- `/api/web/auth/password-reset` 使用独立用途的验证码，发码按现有 Turnstile 策略检查 `web_password_reset`，发码结果与账号是否存在无关。Redis DB 15 的 `{hutao-web-account}:` 前缀保存挑战和限流。找回密码与个人中心分别计算限额。双邮箱验证码在同一次校验中消费，状态与账号、当前邮箱和安全戳关联。验证码有效期 10 分钟，重发间隔 60 秒，错误 5 次失效。
- 邮件通过有界后台队列复用 SMTP。取得队列名额后才预留发码配额并替换当前验证码。SMTP 接受邮件后的连接清理异常只记录错误类型。进程重启或投递失败后可以重发。请勿记录验证码、邮箱全文或凭证。相关接口沿用 `/api/web` 的请求过滤和 `no-store`。
- 自助换绑在数据库提交前清理两个地址的旧桌面验证码，避免旧凭证在新绑定生效后仍可使用。清理后若数据库提交失败，需要重新申请受影响的桌面验证码。
- `WebPortalHttpTests` 的个人中心集成测试使用隔离 MySQL、Redis、模拟邮件与 GitHub。每次运行使用独立 Redis 前缀并只清理自己的键。先构建静态网站，再运行 `browser/portal.cjs` 验证翻卡、找回密码、个人中心和筛选菜单。
