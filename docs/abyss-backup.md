# 深渊记录云备份

原生桌面客户端使用通行证 Bearer 凭据，通过 HTTPS 备份当前账号的深境螺旋、幻想真境剧诗和幽境危战记录。Swagger 位于 `/swagger/AbyssBackup/swagger.json`。网页 Cookie、第三方应用令牌和祈愿授权范围均不能调用这些接口。

每个通行证可以保存 **5 个游戏 UID**，与祈愿备份独立计数。同一 UID 的三种玩法共用一个名额。不同通行证的同名 UID 独立保存。祈愿云有效期内或持证开发者可以上传、删除。到期后可继续列出和下载。通行证注销会删除其档案。

## 接入步骤

所有请求使用 `Authorization: Bearer <通行证访问令牌>`，POST 请求使用 `Content-Type: application/json`。按 HTTP 状态和外层 `retcode` 处理响应，成功时读取 `data`。登录、权益和 UA 拒绝可能以 HTTP 200 返回非零 `retcode`。接口响应均为 `no-store`。

| 请求 | 输入与返回 |
|---|---|
| `GET /AbyssBackup/Entries` | 返回 `Archives`、`RemainingSlots` 和账号级 `CreateRevision`。首次删除前 `CreateRevision` 可为空或省略。每个档案有 `Uid`、`Revision`、`UpdatedAt`、`Kinds`，各玩法含 `Kind`、`Count`、`Revision`。空档案仍占一个名额。 |
| `GET /AbyssBackup/Manifest?Uid=100000001` | 返回 `Archive` 和 `Items`。按玩法升序、期号降序列出 `Kind`、`ScheduleId`、`ContentHash`、`Revision`、`UpdatedAt`，不含正文。首次备份尚未建立档案时返回 404。 |
| `POST /AbyssBackup/Upload` | 单 UID 跨玩法上传。逐条检查 `data.Items`，汇总字段为 `Created`、`Updated`、`Unchanged`、`Conflicts`。 |
| `POST /AbyssBackup/Retrieve` | 按请求顺序返回分期元数据及 `Payload` 数组。指定期次不全时整个请求返回 404，刷新清单后重试。 |
| `POST /AbyssBackup/Delete` | 删除明确选定的范围，返回删除的期数。必须提交对应版本并在客户端二次确认。 |

### 上传

`Payload` 为本地 SQLite 的单期数据对象，直接嵌入请求。不要携带 `InnerId`、账号标识、登录凭据或整个米游社响应。UID 为 9 位非零开头的数字，10 位时须在该格式前加 1。期号是正整数，须与正文一致。支持历史期次。

| Kind | 本地表与字段 | 期号路径 | 采集规则 |
|---|---|---|---|
| 1 | `spiral_abysses.SpiralAbyss` | `schedule_id` | 包含未挑战或跳层的已保存记录 |
| 2 | `role_combats.RoleCombatData` | `schedule.schedule_id` | `has_data=true`。即使 `has_detail_data=false`，当前客户端读档仍要求 `detail` 和 `detail.fight_statisic` 对象，保留原始拼写 |
| 3 | `hard_challenges.HardChallengeData` | `schedule.schedule_id` | `single` 或 `mp` 至少一个有数据，两种模式放在同一期，包含 `blings`。未取得最佳成绩时允许缺少 `best`，显示结果前需检查其是否存在 |

新增前先读取 `Entries`，将返回的 `CreateRevision` 原样放在上传请求顶层。下面是该字段为空时一条尚未挑战的螺旋记录。

```json
{
  "Uid": "100000001",
  "CreateRevision": null,
  "Items": [{
    "Kind": 1,
    "ScheduleId": 120,
    "Payload": {
      "schedule_id": 120, "start_time": 1778904000, "end_time": 1781582400,
      "total_battle_times": 0, "total_win_times": 0, "max_floor": "",
      "reveal_rank": [], "defeat_rank": [], "damage_rank": [],
      "take_damage_rank": [], "normal_skill_rank": [], "energy_skill_rank": [],
      "floors": [], "total_star": 0, "is_unlock": true
    }
  }]
}
```

- 每次 1 至 20 期，不能重复同一玩法和期号。上传请求体上限 4 MiB、单期 1 MiB。每期数组元素合计最多 4,096 个，战斗单元最多 128 个，每场最多 16 个成员。使用客户端原始字段名，禁止大小写冲突和重复属性。剧诗效果的 `links` 字典键使用无前导零的十进制 ID。校验失败不保存整个批次。
- 每期只保留一份。首次上传不传 `ExpectedRevision`。客户端应按通行证、UID、玩法和期号保存**上次成功同步**的版本和本地内容基线。普通更新携带该版本。不要直接把刚查到的最新版本当作本地基线。
- `Created`、`Updated`、`Unchanged` 均返回可保存的版本、摘要和云端更新时间。相同内容重传不会推进版本。内容摘要由服务器对类型化映射后的对象按属性名排序、保持数组顺序并计算 SHA-256，返回小写十六进制。不同客户端应复用返回值，避免直接对本地缩进文本计算摘要。
- `Conflict` 与同批其他项独立处理。原因 `Revision` 表示缺少或使用了过期版本，`EmptySpiral` 表示空白螺旋将覆盖已有战绩。先取回云端记录，用户选择覆盖后再带返回的 `ExpectedRevision` 和 `ConfirmOverwrite=true` 重试。确认标志不能跳过版本校验。原因 `Deleted` 表示指定的旧版本已经不存在，客户端不得自动重建。用户主动重新备份时才移除旧版本提交。
- 删除任一范围都会更新当前通行证的 `CreateRevision`，即使最后一个 UID 已被删除。发生网络错误时仅重试原始请求，保持原有 `CreateRevision` 和 `ExpectedRevision`。不能把新查到的版本填入旧队列自动重发。
- `Conflict` 的原因是 `CreateRevisionChanged` 时，表示该通行证自选择备份内容后发生过删除，可能涉及其他 UID。停止自动重试，重新读取 `Entries` 并核对清单。只有用户重新选择要新建的期次后，才用最新 `CreateRevision` 构造新请求。`ConfirmOverwrite` 不能绕过此检查。已有期次仍根据各自版本处理。
- 缺少期次不会触发云端删除。大批量备份按条数和字节数同时分批。未知字段可含 JSON 空值和含空值的数组，已知列表不接受空元素。

### 恢复与删除

恢复的示例请求如下。

```json
{"Uid":"100000001","Items":[{"Kind":1,"ScheduleId":120},{"Kind":3,"ScheduleId":7}]}
```

每批读取 1 至 20 期，正文上限 16 KiB。单次读取使用一致性事务。跨批次恢复时核对各项版本，有变化时刷新清单。按对应客户端类型反序列化后以 UID、玩法、期号匹配本地记录。已有项保留本地 `InnerId`，新增项由本地生成，成功后刷新视图缓存。旧版以字符串保存的时间戳会按现行模型规范化，空集合与未提供的可选集合保持区别。云端时间只表示备份时间，不能据此判断设备战绩的新旧。

删除正文上限 2 KiB。下列示例中的版本应替换为清单返回的实际 GUID。

| Scope | 示例 |
|---|---|
| 单期 | `{"Uid":"100000001","Scope":"Schedule","Kind":1,"ScheduleId":120,"ExpectedRevision":"<Items 中该期的 Revision>"}` |
| 单玩法 | `{"Uid":"100000001","Scope":"Kind","Kind":1,"ExpectedRevision":"<Archive.Kinds 中该玩法的 Revision>"}` |
| 整份档案 | `{"Uid":"100000001","Scope":"Archive","ExpectedRevision":"<Archive.Revision>"}` |

清空单个玩法或最后一期仍保留空档案。只有删除整份档案才释放名额。单玩法版本只随该玩法变更，档案版本随任何玩法变更。删除不可撤销，遇到 409 应重新读取并核对，禁止自动扩大删除范围。

| retcode | 含义与处理 |
|---|---|
| 514002 / 513001 | 登录失效或缺少上传、删除权益 |
| 511004 / 511005 | 检查客户端名称与版本 |
| 519001 | UID、范围、期号、批次或数据结构无效，检查请求并缩小批次 |
| 519002 | 当前账号下找不到指定档案或期次 |
| 519003 | 删除目标已变更，刷新后重新确认 |
| 539001 | UID 名额已满 |
| 559001 | 备份服务异常，保留本地记录并稍后重试 |

请求体超出入口限制也可能直接收到 HTTP 413。

## 数据关系与统计口径

以下表名省略公共前缀 `abyss_`。正式字段和索引以 `AddAbyssBackups` 迁移为准。

```mermaid
erDiagram
    archives ||--o{ records : owns
    records ||--o{ battles : contains
    battles ||--o{ battle_avatars : slots
    records ||--o| spiral_summaries : spiral
    spiral_summaries ||--o{ spiral_floors : floors
    spiral_floors ||--o{ spiral_chambers : chambers
    spiral_chambers ||--o{ spiral_battles : halves
    spiral_battles |o--|| battles : battle
    records ||--o| theater_summaries : theater
    theater_summaries ||--o{ theater_rounds : rounds
    theater_rounds |o--|| battles : battle
    theater_rounds ||--o{ theater_round_buffs : choices
    theater_round_buffs }o--|| theater_buff_definitions : uses
    records ||--o| hard_summaries : hard
    hard_summaries ||--o{ hard_modes : modes
    hard_modes ||--o{ hard_challenges : challenges
    hard_challenges |o--|| battles : battle
```

| 数据表 | 一行代表的内容 |
|---|---|
| `create_revisions` | 每个执行过删除的通行证至多一行，仅保存通行证 ID 和最新的新建版本。随通行证注销清除。 |
| `archives` | 一个通行证下的一个 UID，唯一键 (UserId, Uid)。Region 取 UID 倒数第 9 位，1 至 4 合并为 1，5 至 9 保留原值。Revision 及对应的 SpiralRevision、TheaterRevision、HardRevision 与战绩在同一事务内更新。重复上传和冲突不推进版本。 |
| `records` | 一期，唯一键 (ArchiveId, Kind, ScheduleId)。SchemaVersion 为映射版本，Revision 每次实际更新时更换，StartTime、EndTime 为来源时间。 |
| `battles` | 螺旋半场、剧诗一幕或幽境一次敌人挑战。FinishedAt 是完成时间，DurationSeconds 是官方提供的耗时，无来源时留空。 |
| `battle_avatars` | 一个出战位置，主键 (BattleId, Slot)，按原始顺序从 0 编号。AvatarId 支持反查。SourceType 区分自有、试用和借用。Constellation 只来自幽境的 rank。 |
| `extensions` | 未来新增的单个未知字段。按 JSON Pointer 定位，保留原始 JSON 值文本，避免大整数精度丢失。每期最多 128 项，路径和值合计最多 16 KiB。扩展为正式字段时需迁移旧值并验证往返。 |
| `spiral_summaries`、`spiral_rankings` | 期次成绩及跳层状态，六类排行按类别和顺序分别保存。 |
| `spiral_floors`、`spiral_disorders`、`spiral_chambers`、`spiral_enemies`、`spiral_battles` | 层、地脉异常、间、按上下半区分的敌人、半场战斗。星数属于层或间。 |
| `theater_summaries`、`theater_stats`、`theater_medals` | 期次、按 IsDetail 区分的两套统计和各自的奖章幕次。 |
| `theater_reserves`、`theater_avatar_stats` | 预备角色和角色统计。保留 Value 原文，可解析时另存 NumericValue。 |
| `theater_rounds`、`theater_enemies` | 幕次和各幕敌人。普通幕与特殊幕可能有相同 RoundId，按 Ordinal 恢复。 |
| `theater_buff_definitions`、`theater_round_buffs` | 期内卡片定义及每次使用。选择卡片和生效增益分别保留顺序与强化状态。 |
| `theater_splendours`、`theater_splendour_effects`、`theater_effect_definitions`、`theater_effect_links` | 每幕增益、等级效果顺序、期内效果定义、关联字典键及值。 |
| `hard_summaries`、`hard_modes`、`hard_challenges` | 幽境期次、单人与联机两种模式、独立挑战。BestSeconds 属于该模式，单场耗时记录在 battles。 |
| `hard_monsters`、`hard_monster_tags`、`hard_monster_descriptions` | 敌人 ID 和展示信息、标签及有序描述。 |
| `hard_best_avatars`、`hard_bling_avatars` | 伤害排行、上榜角色。来源 dps 按 DamageType 区分最强一击和最高总伤害，不能当作每秒伤害。 |

备份仅供本人恢复。现有公共统计、定期清理、深渊上传奖励和第三方授权均不读取这些表。未来开展跨用户研究需另行确定授权和样本口径。以下查询用于隔离的模拟数据验证，按战斗聚合阵容，保留同一组合重复出场的次数。

```sql
WITH teams AS (
    SELECT BattleId, GROUP_CONCAT(AvatarId ORDER BY AvatarId SEPARATOR ',') AS composition
    FROM abyss_battle_avatars
    GROUP BY BattleId
)
SELECT r.Kind, r.ScheduleId, t.composition, COUNT(*) AS appearances
FROM teams t
JOIN abyss_battles b ON b.Id = t.BattleId
JOIN abyss_records r ON r.Id = b.RecordId
GROUP BY r.Kind, r.ScheduleId, t.composition;
```

平均耗时应从战斗表按所需范围聚合。将成员与伤害榜同时展开会重复计算同一场战斗。角色出场次数无法推算角色持有率。每期仅保留最后提交的版本，无法还原所有挑战尝试。

档案列表在数据库按档案和玩法统计，每个通行证最多返回 15 组计数。清单按 UID 返回所有期次的元数据，批量下载使用同一事务快照。容量评估应按实际保存的 UID 数、每个 UID 的期数和每期出战位置数估算。当前限制每次请求的规模与每个通行证的 UID 数，不限制累计期数。

## 部署、验收与回滚

1. 备份数据库，确认库名长度符合提供程序要求。依次应用 `20261218071407_AddAbyssBackups` 和 `20261218081824_AddAbyssCreateRevisions`，共新增 34 张表。MySQL 中断后可重跑同一迁移。若已试用旧版备份接口，先停写并清除旧的自动重试队列，旧版删除没有留下新建版本。所有处理备份写入的实例升级后再放开流量。
2. 确保代理允许 4 MiB 上传。入口禁记凭据、请求和响应正文。UA 管理页可独立启用五个接口的校验，不改现有名单或默认开关。
3. 在隔离 MySQL 8 和 Redis 设置 `HUTAO_EXPORT_TEST_MYSQL` 与 `HUTAO_EXPORT_TEST_REDIS`，运行 Server 测试项目。测试会创建并清理独立数据库。默认 SQLite 测试无需外部服务。
4. 需要核对客户端存档时，在本机将 `HUTAO_ABYSS_TEST_DB` 指向已关闭客户端且无 WAL 或回滚日志的受信任 SQLite 文件，同时传入 `-p:HutaoClientSourceRoot=<客户端源码目录>`。使用只读挂载和本机隔离数据库。该测试仅读取三张战绩表，用合成 UID 写入测试库，并比对客户端反序列化结果。客户端源生成数值标识和资源名由测试适配器替代。
5. 回滚应用时先暂停备份流量，保留表。必须降级数据库时，停止写入，等在途请求结束后备份所有 `abyss_` 表及关联账号。降至 `AddAbyssBackups` 会丢失新建版本，降至 `AddWebDiscordSettings` 会删除全部私人战绩。恢复数据及新建版本并验证归属后才能重新开放接口。
