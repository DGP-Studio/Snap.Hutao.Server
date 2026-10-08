# Snap.Hutao.Server – Agent Handbook

欢迎来到 Snap.Hutao.Server 仓库。本指南面向未来的 AI Agent，帮助快速了解项目背景、目录结构、开发流程以及常见注意事项。

## 仓库概览
- **项目类型**：ASP.NET MVC Web API，配合 Quartz 任务、EF Core、Redis、Sentry等组件。
- **主要目标**：为胡桃客户端及相关服务提供后端接口，同时暴露部分静态页面（例如 `wwwroot/redeem.html`）。
- **代码风格**：启用 StyleCop Analyzers，自带 `stylecop.json`；所有 C# 源文件都包含版权头部注释。

## 目录速览
```
/ (仓库根目录)
├── src/                 解决方案与部署脚本
│   └── Snap.Hutao.Server/
│       ├── Snap.Hutao.Server.sln  主解决方案
│       ├── Dockerfile, docker-compose.yml, run.sh 等部署资产
│       └── Snap.Hutao.Server/     具体 Web API 项目（见该目录下 AGENTS.md）
├── README.md
└── LICENSE
```
进入子目录前，请先检查是否存在额外的 `AGENTS.md`，遵循就近原则：越靠近文件的说明优先级越高。

## 控制器接口文档规范
- 所有公开的控制器动作（HTTP 接口函数）必须使用 `[SwaggerOperation]` 特性提供 `Summary` 与 `Description`，描述应指导对接方完成调用。
- 当使用 `[SwaggerOperation]` 提供文档时，避免额外编写会与之重复的 XML 注释；仅在无法通过特性表达时再补充其他注释。
- `Description` 推荐使用多行原始字符串并包含：
  - 请求体或查询参数中需要关注的字段列表。
  - 调用方的注意事项，但不得泄露内部实现细节（例如加密方式、数据库结构等）。
- 说明文字应保持简洁、面向调用方，避免暴露内部实现。

## 编码与提交守则
- 先阅读并遵守子目录的 `AGENTS.md`。
- 不得移除或修改现有版权头部注释。
- PR/提交信息需清晰描述改动目的；若引入 Breaking Change，需在说明中明确指出并更新相关文档。

如需在仓库任意位置新增说明，请补充或更新对应 `AGENTS.md`，确保后续 Agent 能快速接手。祝开发顺利！

## 云端祈愿记录网页导出

- 页面入口为 `/gacha-export.html`，接口位于 `/GachaLog/WebExport`，相关服务在 `Service/GachaLog/WebExport`。页面查询的是胡桃账号已上传的原神数据，不访问客户端本地记录或米游社。
- 网页导出允许服务到期账号取回尚存的数据，包括被排除出统计的 UID；不要给新接口加 `ValidateGachaLogPermission`，也不要改变现有客户端接口权限。
- 默认关闭功能。在现有配置的 `App:GachaWebExport` 中设置 `Enabled`、`SiteKey`、`SecretKey`、`AllowedHostnames`；配置缺失时拒绝发送和导出。`AllowedHostnames` 是精确域名数组，不包含协议、端口或通配符。Secret Key 使用环境变量 `App__GachaWebExport__SecretKey` 或部署侧秘密配置，禁止写入仓库。
- `TrustedProxies` 默认空数组，可配置实际入口代理的 IP 或 CIDR。仅可信代理提供的单个 `X-Real-IP` 用于限流；入口代理必须覆盖该请求头，不能透传用户提供的值。未配置时使用连接来源 IP，代理后方的访问者会共用代理 IP 配额。
- Redis 使用现有 `App:RedisAddress`、数据库 15 与 `{gacha-web-export}:` 独立前缀。验证码有效期 10 分钟，重发间隔 60 秒，错误 5 次失效；发送限制为每邮箱每小时 5 次、每 IP 每小时 20 次，验证限制为每 IP 每分钟 10 次。邮件复用现有 SMTP 配置。
- 导出会话有效期 15 分钟，浏览器仅在内存中保存，通过 `X-Gacha-Export-Token` 传递，不能用于其他账号接口。邮箱存放在 `UserName`，按 Identity 规范化用户名查询，不按 `Email` 查询。邮箱改变或账号删除后撤销会话。
- 导出 UIGF v4.1，与当前客户端版本兼容；记录数字字段输出字符串，时间输出 UTC，`timezone` 为 0。选中 UID 必须全部属于已验证账号；混入其他账号 UID 时整体拒绝。每次最多选择 100 个 UID，不分页截断其记录。
- 接口响应设置 `no-store`。不得记录验证码、凭证、请求体或导出正文；Sentry 丢弃此接口组的事件和事务，并全局移除导出凭证请求头。无数据库迁移。

### 验证方式

- 运行 `dotnet test src/Snap.Hutao.Server/Snap.Hutao.Server.Tests/Snap.Hutao.Server.Tests.csproj`，默认执行 SQLite、HTTP 与服务测试。
- 设置 `HUTAO_EXPORT_TEST_REDIS` 为隔离 Redis 的连接配置，`HUTAO_EXPORT_TEST_MYSQL` 为隔离 MySQL 8 的连接字符串后执行同一命令；测试会创建并删除唯一的 `hutao_export_test_` 数据库，不得提供生产数据库服务。未设置对应变量时，集成测试显式跳过。
- 在 WSL 中运行临时 Docker 服务时，保持前台 WSL 进程直到测试结束，避免发行版空闲退出导致容器被停止。MySQL 初始化阶段的 Unix socket 可以提前响应，应使用 `mysqladmin ping -h 127.0.0.1 --protocol=tcp` 确认正式 TCP 服务就绪。
- 可额外传入 `-p:HutaoClientSourceRoot=<Snap.Hutao 客户端 src/Snap.Hutao/Snap.Hutao 的绝对路径>`，使用 .NET 10 SDK 的 C# 14 编译客户端原始 JSON 模型、转换器、版本分发及导入逻辑，运行实际客户端代码的兼容测试。仅 UI 元数据、生成构造函数、调度和仓库 IO 使用测试适配器，不修改客户端仓库。
- 浏览器测试在测试项目的 `browser` 目录：安装 npm 依赖并执行 `npx playwright install chromium` 后运行 `npm test`。截图写入仓库 `output/playwright`。测试以本地静态服务器、模拟邮件/API/Turnstile 校验 UI 状态，不代表生产 CAPTCHA 或 SMTP 已完成验收。
- 上线前配置真实域名、Turnstile 与 SMTP，用真实邮箱完成发送、验证、下载及重新导入客户端的端到端验收。不需要修改或关闭现有 reCAPTCHA 流程。
