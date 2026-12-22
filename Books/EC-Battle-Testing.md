# EC 战斗测试规范

与[战斗开发规范](EC-Battle-Development.md)配套。首次核对版本为 `TE_EC` 的 `a0a46046`。以下命令从仓库根目录执行。先声明本次允许变化的结果，再选择对应测试和对照数据。

## 1. 三类断言分别维护

| 类型 | 数据来源 | 判断依据 | 发生差异时 |
|---|---|---|---|
| 机制测试 | 用例内构造的小场景、固定种子和精确输入 | 逐步断言扣血、层数、触发顺序、时间边界和资源归属 | 先复现，再定位实现或规则变化。单纯调表不能改变独立机制样例 |
| 配置集成测试 | 当前工作簿经 Luban 导出的真实类型和 bytes | 验证外键、组合合法性、入口挂载、错误诊断和实际战斗效果 | 追查源表、导出结果、映射及生效位置。新增有效组合需能跑通，非法组合需在规定阶段拒绝 |
| 版本基线测试 | 指定提交、配置、种子、命令或录像以及旧输出 | 结果保持型改动要求相同输入产生相同状态。有意调参要解释首个差异及其后果 | 保留旧值和新值，检查未受影响的对照组，再按需求更新有意变更的预期 |

**写新测试时按断言归类。** 机制用例使用独立输入。配置用例从表中取值并检查业务约束。基线断言绑定明确版本和场景。预期值必须可从规则或历史对照独立得到，避免直接调用待测公式算预期。

[机制用例](../Tools/BattleSim/EffectChecks.cs) 使用固定输入验证冰爆、汲取及其他效果。[配置检查](../Tools/BattleSim/ConfigChecks.cs) 对真实七表动态检查引用、槽位、效果和启用的被动绑定，逐关运行四档倍速。另用独立的内存表验证 8 种非法输入、乱序效果行和 Legacy 兼容。`unboundSkills` 列出未被当前关卡槽位和启用绑定引用的技能，例如默认关闭的 4101。映射成功仅说明定义有效，特定触发条件还要用实战用例覆盖。

[版本基线](../Tools/BattleSim/BaselineChecks.cs) 单独检查原版两关、无操作结果、默认槽位的 7 个普通技能和 11 条效果、指定历史录像与军团结果。全表统计包含被动载体和它的效果，当前为 8 个技能、12 条效果。

## 2. 可执行入口

### 一键运行

在 Windows 的仓库根目录用 [verify-battle.ps1](../Tools/BattleSim/verify-battle.ps1) 选择验证范围。以下命令只给本次 PowerShell 子进程指定 `RemoteSigned`。默认先构建一次 Release。

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File Tools/BattleSim/verify-battle.ps1 -Category mechanics
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File Tools/BattleSim/verify-battle.ps1 -Category config
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File Tools/BattleSim/verify-battle.ps1 -Category baseline
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File Tools/BattleSim/verify-battle.ps1 -Category performance -Units 10000
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File Tools/BattleSim/verify-battle.ps1 -Category full
```

| 模式 | 范围 |
|---|---|
| `mechanics`（默认） | 独立构造机制、生命周期、会话、移动打断及 V2～V4 规则样例，可脱离正式 bytes 和 JSON 数据运行 |
| `config` | 完整七表、所有关卡、最低 ID 的波次关卡 72 组回放矩阵。调平衡优先使用 |
| `baseline` | 历史技能 JSON、固定版本关卡与输入录像、两种万单位终局及状态哈希 |
| `performance` | 波次移动基准，另按 `-Units` 指定数量运行数值和空间军团，默认 10000 |
| `full` | 组合机制、配置、回放矩阵、历史样例、版本基线、移动和固定万单位对照。军团只跑一轮四档倍速 |

脚本覆盖 BattleSim 范围，Luban 导出、Unity 和设备验收按第 6 节及仓库工作流另行取证。每次创建独立的 `UnityProject/.codex/runs/battle-verify-*` 目录，终端打印 `summary.json` 路径。汇总包含各步参数、开始与结束时间、状态、退出码和日志路径。

- `-BytesDirectory` 指向候选导出目录。默认读取仓库 `UnityProject/Assets/AssetRaw/Configs/bytes`。`mechanics` 使用独立数据。两种军团读取 `duel.json`，历史技能读取 `scene-skills.json`。
- `-Recording` 在 `config`、`baseline` 或 `full` 中额外回放指定文件。配套 bytes 必须一致。`-OutputDirectory` 指定本次报告的父目录。`-NoBuild` 仅在确认二进制和当前源码一致时使用。
- 默认遇到异常即停。`-ContinueOnFailure` 保留后续独立步骤的结果，构建失败始终停止。脚本退出码 `0` 表示通过，`3` 表示版本差异 `drift`，`1` 表示执行或断言失败。多个问题并存时失败优先。命令行参数绑定错误由 PowerShell 自身报告。

例如，在隔离副本将冰爆伤害从 145 调至 180 后，`config` 应继续校验映射与倍速一致性，`baseline` 应报告差异。先对照日志里的具体技能、指纹和终局，再判断变化是否符合需求。基线更新需要单独审查。

### 直接使用模拟器

使用支持 .NET 8 目标的 SDK 和对应运行时。首次运行或源码、生成类、bytes 变化后先构建。以下 PowerShell 命令可直接复制，后续命令在同一窗口使用 `$sim`。

```powershell
dotnet build Tools/BattleSim/BattleSim.csproj -c Release
if ($LASTEXITCODE -ne 0) { throw 'BattleSim build failed' }
$sim = 'Tools/BattleSim/bin/Release/net8.0/BattleSim.dll'
dotnet $sim 1
```

`1` 先运行 [Checks.Run](../Tools/BattleSim/Checks.cs)，再运行一局 `duel.json`。检查 `Core checks passed` 和进程退出码。核心检查包含机制、默认回放矩阵和两个正式关卡。构建失败时停止使用旧二进制。批量执行应逐条保存命令、退出码和失败输出。

| 入口 | 实际用途 |
|---|---|
| `dotnet $sim --mechanics` | 纯机制、独立场景、生命周期和录像版本专项 |
| `dotnet $sim --config` | 动态校验七表、效果映射和 8 个表级负例，按关卡实测 |
| `dotnet $sim --effects` | 效果排序、分段引用、吸血、定义快照及 `--config` 的检查 |
| `dotnet $sim --baseline` | 关卡、无操作、默认技能和随仓库保存的 V1 录像，差异退出码为 3 |
| `dotnet $sim --army-baseline` | 固定 10000 单位两种军团，对比四档速度和版本结果，差异退出码为 3 |
| `dotnet $sim --hits` | 单体、锁点、范围边界、嵌套查询、移动碰撞、穿透与溅射 |
| `dotnet $sim --buffs` | 刷新、叠层、分来源、周期、驱散、免疫与回调重入 |
| `dotnet $sim --passives` | 血线、概率、内部冷却、优先级、反击、预算与解绑 |
| `dotnet $sim --ownership` | EC 挂载、失败回滚、订阅和借用宿主的回收 |
| `dotnet $sim --waves` | 波次移动、打断、空窗、无操作与倍速结果 |
| `dotnet $sim --stage 1`、`dotnet $sim --stage 2` | 正式波次与单挑。可在关卡 ID 后传入另一套完整的 bytes 目录 |
| `dotnet $sim --skills` | 默认验证 `scene-skills.json` 历史样例。可在命令后传入另一个技能 JSON 文件 |
| `dotnet $sim --matrix` | 最低 ID 波次关卡的 72 组逐 Tick 比较，检查非法命令和配置变化 |
| `dotnet $sim --replay` | 独立 V2～V4 规则用例和 `--matrix` 的检查 |
| `dotnet $sim --replay $recording` | 回放指定 JSON，比较四档倍速终局。可在录像路径后追加配套 bytes 目录 |
| `dotnet $sim --army 10000`、`dotnet $sim --spatial 10000` | 使用 `duel.json` 的万单位数值、空间军团对照。可在单位数后追加独立对战 JSON |
| `dotnet $sim --armies 10000` | 使用 `duel.json` 连续运行两种军团，无需重复核心检查 |
| `dotnet $sim --wave-bench` | 正式波次移动基准，依次测 100、1000、2500、5000、10000 个敌人 |

`$recording` 表示已有录像 JSON 的实际路径。直接调用 DLL 时默认从输出目录 `Configs` 读取配置。`--config`、`--effects`、`--baseline`、`--matrix`、`--wave-bench`、`--stage ID` 和 `--replay 录像文件` 的末尾都可以追加完整的 bytes 目录。验证候选 schema 时，使用对应生成类构建隔离副本。读取器检查表计数和未消费的尾部字节。直接调用 DLL 时参数用法错误返回 2。

命令解析以 [Program.cs](../Tools/BattleSim/Program.cs) 和 [StageRunner.cs](../Tools/BattleSim/StageRunner.cs) 为准。`--skills` 与 `--stage` 的同名技能 ID 可以指向不同技能。`--stage` 输出的 `damage` 是主动技能首条伤害行的固定值，完整伤害需观察实际结算。

## 3. 按改动选择验收

下表列出受影响的逻辑检查。多类改动取并集，已由同一次运行覆盖的断言可复用结果。按[客户端验证规则](../UnityProject/AGENTS.md)补齐 C#、资源、Unity 及目标平台证据。

| 改动 | 建议最小逻辑验证 | 还要检查 |
|---|---|---|
| 只调现有数值 | 严格隔离导出、`--config`、`--matrix` 和未受影响的对照 | 实际变化、引用共享范围、预期指纹变化。用 `--baseline` 查看固定版本差异 |
| 新技能、效果、伤害或治疗 | `1`、`--effects`、受影响关卡 | 新机制的独立样例、合法与非法配置，兼容路径涉及旧技能时加 `--skills` |
| 选敌、范围、投射物 | `--hits`、`--waves`、`--replay` | 边缘、同距离、阵营、目标移动和死亡。空间热路径加 `--spatial 10000` |
| Buff 或被动 | 对应的 `--buffs`、`--passives` 和 `--replay` | 有效与失效、来源、重入、重复绑定、跨 Tick 连锁。共用伤害链时加 `1` |
| 时钟、实体、会话、胜负 | `1`、`--ownership`、`--waves`、两关 | 同帧死亡、清理、宿主复用、暂停、超时、重开。热路径补充两种军团 |
| 录像、随机、排序 | `--replay` 和已有录像文件 | 固定种子、规则版本、配置指纹、第一处分歧。改变随机流时检查各消费者 |
| 修改表结构或导出模板 | 严格隔离生成、映射构建、负例、受影响关卡、新旧录像 | 客户端加载、资源释放、旧配置兼容或明确拒绝、同版产物 |
| 只改表现或 UI | 相关场景的相同输入对照 | Unity 交互、快照合并、资源归还、画面。若影响输入，补回放矩阵 |
| 性能优化 | 同场景前后对照，执行涉及的军团、移动或专项压测 | 先确认结果一致，再比较耗时、分配及对象存量 |

**缺陷修复**应先构造可失败的最小复现，再验证修复和相邻正常路径。**新增机制**至少覆盖成功、无效条件和结束清理。每个新测试接到可执行入口，说明输入、动作和预期。只有日志输出、缺少断言的观察要标注为人工核对。

## 4. 关键机制的边界用例

| 主题 | 输入与必须观察的结果 |
|---|---|
| 伤害、吸血和救活 | 两目标各受 145 点伤害。甲有 105 血和 20 盾，乙有 265 血。吸血 15%，分别回复 15、21，共 36。甲死亡跳过冻结。完全吸收时有效扣血为 0，后置救活不产生击杀 |
| 前摇、命中和重复释放 | 前摇中移动目标、锁点后离开、死亡、禁技、重施。检查释放位置、取消和冷却。外层圆形 3 个目标嵌套内层直线 1 个目标，应按原顺序命中 3 + 1 |
| Buff | 同属性续时、周期变更、满层续时、最后一跳、多个来源、来源死亡、延迟期间获得免疫。驱散回调重装、属性回调卸载后检查控制位、属性和存活实例 |
| 被动 | 最大生命 1200，400 降至 360 时未跨线，360 降至 359 时触发。独立样例 400 降至 330 得到 240 盾。设触发帧为 T，恢复至阈值后在 T+299 跨线仍受冷却，恢复并在 T+300 跨线可触发 |
| 被动连锁 | 同目标多段完成后触发。检查零概率、满概率、同优先级、反伤互触、卸载重绑、延迟周期继承来源。构造超限用例，记录根事件与绑定，下一根事件应正常执行 |
| 会话与回收 | 锁定目标死亡、下一波人数变少、最后击杀恰好到达时限、双方同帧死亡、重启、取消加载。按玩法断言胜负，同时核对活跃单位、空间索引、订阅及视图实例 |

真实配表验证建议使用可独立复现的对照。以 `Passive` 绑定 5101 为例，保持同一份生成类、种子、输入及其他配置，只在隔离样本启用该绑定。比较开关前后实际跨线、盾值、内部冷却和录像版本。若默认输入始终未跨线，增加无操作或指定伤害输入来触发被动。

## 5. 确定性、基线与调参

### 三种对比的结论

- [ReplayChecks.cs](../Tools/BattleSim/ReplayChecks.cs) 在 20、25、30 Hz 各自录制参考战斗。每组以 15、20、24、30、60 FPS 及长短帧混合节奏，组合 1、2、4、8 倍速，共 72 次，逐 Tick 比较快照。包含暂停和积压检查。每种逻辑频率分别对照自己的参考战斗。
- `--stage` 与 `--replay $recording` 比较终局 Tick、英雄生命、击杀和结果。`--stage` 对波次在 1 倍速生成参考输入，其他档位播放。单挑各档独立运行。外部录像要额外记录规则版本和配置指纹。
- 代码重构前后比对需要两版独立输出。使用相同配置、种子和输入，在 `WaveBattle.TickCompleted` 读取 `InspectState`，逐 Tick 比较。对单挑按固定步长记录双方生命、位置、护盾、命中时间与终局。快照新增字段时保留旧字段对照并单独验证新字段。

分歧报告至少给出第一处不同的 Tick、实体 ID、字段、期望值、实际值及相关指令。按输入、选敌、命中、结算、状态、被动顺序回查，核对随机流状态与冷却。规则或配置不匹配的录像应在加载时明确拒绝。

### 当前参考值

以下数据对应 `a0a46046`、种子 `20261215`、默认七表、5101 关闭及仓库自带的 `duel.json`。它们是指定输入的版本记录。时间和性能需在目标环境另测。

| 场景 | 当前预期 |
|---|---|
| `--stage 1` | 351 Tick，英雄 927 血，击杀 9，胜利 |
| `--stage 2` | 251 Tick，英雄 142 血，击杀 1，胜利 |
| `--waves` 中的无操作场景 | 378 Tick，英雄 0 血，击杀 5，战败 |
| `--army 10000` | 266 Tick，左 4034、右 0，状态哈希 `12343131449656413486` |
| `--spatial 10000` | 456 Tick，左 0、右 10，状态哈希 `8973653040347309350` |

在 6.4 的独立启用样本中，无操作战败为 400 Tick。[固定 V1 录像](../Tools/BattleSim/Fixtures/wave-v1.json) 来自 6.4 正式工程的 Unity 采录，含 9 条输入，指纹 `222601CEBA409027`。该输入对应 369 Tick、972 血、9 击杀。`--baseline` 会对照此录像，配置或规则不匹配时报告版本差异。其他临时录像和大体积逐 Tick 轨迹保存在本地验收目录。

### 基线更新规则

1. **保持行为的重构**要求同输入结果一致。发现分歧先记录并定位，不能直接以新输出覆盖旧预期。
2. **有意调参**记录被改表、ID、字段、旧值、新值和影响范围。验证预期变化与无关对照。机制用例维持原始输入。同步更新受影响的版本断言或基线说明，并保留调整原因。
3. **新增规则或改变旧语义**检查 [BattleReplay.cs](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/BattleReplay.cs)。可无损还原旧定义时保持兼容。否则明确版本边界，验证新录像可复现、旧输入按策略兼容或拒绝。匹配版本由有效规则决定，当前可出现 v1 至 v4。

## 6. 性能和 Unity 验收

性能对比使用同机、同运行时、Release、同种子及相同负载。注明是否包含视图缓冲、预热、样本数、单位数、时间单位与线程分配口径。异常结果在同条件下复测。项目尚未给出目标设备预算，历史单次耗时仅作对照。

- [ArmyCheck.cs](../Tools/BattleSim/ArmyCheck.cs) 比较四档终局、伤害、治疗、状态哈希、位移与命中计数，检查死亡和活跃索引。它报告整场平均耗时和当前线程分配。状态哈希覆盖有限字段，涉及新机制时同时核对该机制自己的状态。
- [WaveChecks.cs](../Tools/BattleSim/WaveChecks.cs) 的移动基准预热 10 Tick、采样 100 Tick，记录 P50、P95、均值、当前线程分配和 Gen0。先确认目标单位仍存活且实际在移动。
- 密集状态和被动场景记录有效施法及触发数、峰值实例与层数、超限次数、清理后存量。分配量需说明采样窗口。纯逻辑结果不能推导 Unity 渲染帧率或真机表现。

Unity 操作遵循[项目验证规程](../UnityProject/.codex/skills/unity-cli/references/verification.md)。C# 或资源变更应取得对应 .NET 和 Unity 证据。新脚本需核对 Unity 实际编译输入。涉及 `main.unity` 时，根据影响验证进入、移动、施法、血盾显示、暂停恢复、倍速、回放、重开、切模式和退出。配置、资源或会话生命周期变更应记录多次重开前后的实例及引用数量。

`workflow.py verify --profile docs` 面向工程文档与工作流测试。`code` 增加完整解决方案构建。`unity` 的默认筛选器为 `TEngine.Workflow`，战斗机制需另跑命中实际业务的场景。使用同源副本时记录原工程与副本版本、输入差异、执行方法和终态。Editor 结果与 HybridCLR 真机证据分列。

## 7. 交付判定

| 结论 | 判定 |
|---|---|
| 通过 | 所选必需场景实际执行，退出码、断言、用例数量与期望一致，基线变化有依据 |
| 基线差异 | 固定版本结果发生漂移。用例需经业务复核，确认属于预期调参后才更新基线 |
| 失败 | 断言、结果、兼容性或资源回收与预期不符。负例按预期被拒且错误原因匹配时，该负例通过 |
| 阻塞 | 缺输入、工具或目标环境，或筛选到零个用例。写明缺少哪项证据和可复测入口 |

一项改动一份简短记录即可。写明版本、涉及模块和配置、种子与输入、执行命令、实测结果、第一处分歧或预期变化、剩余验证。跨模块任务复用[仓库任务模板](../UnityProject/.codex/templates/task.md)。需要后续开发者复用的规则和稳定用例应随仓库维护，临时日志与截图保存在本地验收目录。
