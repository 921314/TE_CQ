# EC 战斗开发规范

适用于客户端战斗、独立模拟器和战斗配置的开发与审查。以 `TE_EC` 的 `a0a46046` 为首次核对版本。需求改变既有玩法时，应同步更新相关规则、兼容策略和[战斗测试规范](EC-Battle-Testing.md)中的验收样例。

文中“必须”表示跨模块约束，“当前”描述现有实现，“建议”允许根据具体需求调整。公共开发与授权规则见[仓库入口](../AGENTS.md)及[客户端入口](../UnityProject/AGENTS.md)。

## 1. 先判断改哪里

接到需求，先给出一个可观察的例子。说明谁触发、何时触发、选谁、按什么顺序结算、谁得到效果、效果何时结束。只补充会改变实现或验收的细节。调一个现有数值时，记录原值、目标值、使用范围就够了。

| 需求 | 首选修改点 | 何时继续扩展 |
|---|---|---|
| 冰爆伤害、冻结时长、被动概率 | `SkillEffect`、`Buff`、`Passive` 的现有行 | 先反查引用，多个技能共用同一行且只改其中一个时拆分定义 |
| 新技能由已有伤害、吸血、状态组合 | `Skill` 与 `SkillEffect`，再接入单位、关卡或被动绑定 | 查清表字段、映射、执行器和玩法入口能否同时支持 |
| 新数值依据、效果或触发条件 | 对应的 `EffectSpec`、`EffectExecutor`、`PassiveSpec` 或调度规则 | 同步补齐输入校验、运行时定义、缓存比较、回放指纹和反例 |
| 新目标策略、碰撞形状、弹射 | `TargetSystem`、`HitResolver`、`BattleSpace` | 明确目标上限、去重范围、重新选敌时点、并列顺序及未命中行为 |
| 新关卡或关卡规则 | `Stage`、`Wave`，必要时扩展会话、刷怪、AI 或判胜系统 | 玩法的输入、推进或结算契约变化时再考虑新会话 |
| 飘字、血条、护盾、特效 | 快照、`BattleService`、`BattlePresenter`、UI | 缺逻辑信息时先补最小只读数据或有序事件 |

每个能力分别核对 **C# 运行时、正式配置、Unity 表现**。当前 `SkillDefinition` 可表达直线、投射物、穿透及重复释放，但正式 `Skill` 映射只读时序、射程、圆半径等已有字段。被动载体当前限瞬时单体。新增“受击发射火球”需补投放和配置路径，并验证飞行期间的目标、来源与连锁归属。[配置映射](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Config/BattleConfigMapper.cs) · [运行时定义](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Core/Combat/IBattleModule.cs)

## 2. 模块与数据归属

| 位置 | 负责什么 | 必须守住的边界 |
|---|---|---|
| [Core](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Core) | EC 生命周期、属性、逻辑时钟、空间基础 | 与 Rules 共用纯 C# 编译边界，避免耦合具体关卡和资源 |
| [Rules](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules) | 战斗会话、选敌、技能、状态、被动、结算及录像 | 使用局内时钟、实体和确定性随机流。禁止依赖 Unity 对象、场景、动画时长、物理回调或生成表类型 |
| [Config](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Config) | 解析 `GameProto` 数据，校验引用，生成 `BattleSetup` 和只读定义 | 开局完成转换。错误应定位到表、行 ID、字段和引用对象 |
| [Runtime](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Runtime) | 启停、输入、推进会话、资源与取消 | 通过 `GameModule.Battle` 接入。旧会话的异步结果要校验归属，取得的资产与实例按所有权归还 |
| [Presentation](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Presentation) 和 [UI](../UnityProject/Assets/GameScripts/HotFix/GameLogic/UI/BattleMainUI) | 消费快照、表现事件，发送玩家意图 | 战斗结果由逻辑层决定。界面隐藏、特效跳帧、动画取消都不得改变结算 |
| [BattleSim](../Tools/BattleSim) | 模拟、业务断言、回放、性能对照 | 复用正式逻辑和映射。测试可写独立的预期值计算，禁止复制一套生产结算 |

[BattleLogic.csproj](../Tools/BattleSim/Logic/BattleLogic.csproj) 以 .NET Standard 2.1 递归编译 `Core/**/*.cs` 和 `Rules/**/*.cs`。新增 `Config` 源文件时检查 [BattleSim.csproj](../Tools/BattleSim/BattleSim.csproj) 的显式编译项。新增跨程序集依赖时核对 `GameProto`、`GameLogic` 的 asmdef、加载顺序和 HybridCLR 边界。

### 状态由谁持有

- `BattleWorld` 持有本局实体、空间、调度、随机流和缓存。`SkillSpec`、`EffectSpec`、`PassiveSpec` 只保存可共享的定义。相同 ID 可能有不同参数，缓存匹配必须覆盖所有影响行为的字段及嵌套状态。
- 单位的前摇和冷却归 `TimedSkillComponent`，状态实例归 `CombatStatuses`，被动绑定和内部冷却归 `PassiveComponent`。有独立归属、挂卸或回收需求且现有组件无法承载时再加组件。普通技能变体用配置组合。
- 前摇、投射物和延迟任务保留本次施法定义、必要的 ID 和坐标。目标身份与命中时读取的属性分开。跨 Tick 的引用使用局内 ID，执行前复核所属世界、存活和绑定有效性。回调结束后要保存的数据复制为值，伤害和治疗事件可能被复用或销毁。
- 最终死亡先从活跃队列和索引注销，安全时机回收。借用宿主上的单位按归属拆除战斗组件。订阅、修饰器、候选列表和视图实例均需有明确的释放点，覆盖异常、重开和退出。

## 3. 时间、命中和结算

### 一帧逻辑的顺序

1. `BattleLoop.Step` 递增 Tick 并保存移动前位置。`BeforeStep` 消费指令和 AI 请求，随后移动、更新 EC 组件，再处理延迟任务和飞行中的投射物。
2. 玩家输入进入带执行 Tick 和顺序号的命令队列。波次模式在 `BeforeStep` 的 T 帧起手，前摇 D 帧的技能于 `T + D - 1` 释放，下一次同技能最早在 `T + cooldown` 起手。波次主动技 UI 冷却与实际允许释放的时点要一起检查。
3. `AfterStep` 执行玩法判胜，随后做死亡清理。波次模式同帧英雄死亡优先判败，存活时最后一击优先于超时。军团双方同时清空判平。`Advance` 可以在一次渲染中推进多 Tick，暂停时停止推进，长帧积压保留到后续帧。

持续时间、周期、前摇与冷却以逻辑 Tick 计。秒数换算使用该关卡的 `tick_rate`，说明非整数帧如何取整。空间使用整数厘米。倍率只影响推进量。相同种子、配置和输入，结果应与渲染帧率及倍速无关。[时钟](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Core/Combat/BattleLoop.cs) · [波次会话](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/WaveBattle.cs) · [判胜](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/VictorySystem.cs)

### 目标和投放

- 先确定施法目标，再决定投放方式、几何命中和每条效果的接收者。锁单位在释放时复核存活并取位置，锁点沿用起手坐标。选中单位的射程计入目标半径，点选按精确坐标检查。范围为零的含义按具体字段解释。
- 波次优先手动锁定，否则取最近敌人，等距沿用波次槽位顺序。军团保留就绪队列与单独的随机选敌流，空间最近查询等距时优先较小 ID。范围边缘计入单位半径。直线按半宽判定，扫掠考虑本帧双方相对移动。
- 每个命中目标依次完成效果链。范围查询在嵌套调用期间独占候选列表，退出时用 `finally` 清空归还。遍历顺序影响暴击取样。直接穿透按接触次数衰减并跨帧去重，碰撞溅射按现有规则使用完整伤害。重复投放各自维护接触记录。

[选敌](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/TargetSystem.cs) · [命中](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/Ability/HitResolver.cs) · [投放与延迟](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/SkillSimulation.cs)

### 数值与事件

- `DamageEvent` 锁定受击者。沿用基础伤害、增伤、暴击、穿透衰减各自的取整位置。正伤害向上取整并限幅。`BasicAttack` 使用攻防公式，`Flat = 0` 表示零伤害。旧版固定值和攻击系数均为零时走攻防公式。
- 先执行双方前置行动点，再扣盾和生命，随后触发后置行动点并复核存活。影响本次扣血的减伤、免死或后置救活放入对应同步时机。`HealthDamage` 取生命扣减前后差值，排除盾吸收和过量伤害。伤害显示值可包含这些量，直接拿来算吸血会改变结果。
- `seq` 决定效果顺序。吸血的 `from_seq` 只能指本技能本次命中里较早的伤害段。逐目标、逐段按实际扣血乘 `ratio_bp` 后向下取整。目标死亡后跳过依赖存活目标的操作，已发生的扣血仍可供存活施法者吸血。普通护盾取现有值与新值的较大者。
- 百分比和万分比的乘法使用足够宽的中间值。`ratio_bp`、`chance_bp`、`threshold_bp` 的 10000 为 100%，`*_pct` 为整数百分数，`Unit.crit` 为 0 到 1。保持旧值的转换位置唯一。

[伤害与治疗](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/CombatResolution.cs) · [效果执行](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/Ability/EffectExecutor.cs)

## 4. 七表配置与扩展

配置源为 [Battle.xlsx](../Configs/GameConfig/Datas/Battle.xlsx)，表注册见 [__tables__.xlsx](../Configs/GameConfig/Datas/__tables__.xlsx)。先核实实际字段与 [BattleConfigMapper](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Config/BattleConfigMapper.cs) 的允许组合。按仓库 `luban-dev` 流程隔离导出和验证，生成类与 bytes 必须同版，正式覆盖按仓库授权流程执行。生成文件的变更追溯至源表、模板或导出参数。

| 工作表 | 编辑与检查 |
|---|---|
| `Unit` | `skill_id` 指向 `Basic / EnemyUnit`，检查射程、移动、半径、属性和表现资源。按 `Passive.unit_id` 找到绑定 |
| `Skill` | 新技能优先 `Rows`。普攻与主动的 `cooldown ≥ delay ≥ 1`。波次主动使用 `Active / EnemyPoint`。被动使用 `Passive / Self` 或 `Passive / EventSource`，前摇、公共冷却、射程、半径均为 0 |
| `SkillEffect` | 效果行 ID 唯一，`skill_id + seq` 唯一且序号为正。建议按 10 递增。逐行检查操作、接收者、依据、数值、暴击开关和引用 |
| `Buff` | 确定生效延迟、持续帧、周期、叠层上限、来源范围、控制位、标签、免疫及驱散类型 |
| `Passive` | `id` 标识绑定，`unit_id` 和 `skill_id` 标识拥有者和被动载体。核对 `trigger_event`、条件、概率、冷却、优先级、连锁开关及 `enabled` |
| `Stage` | 核对玩法入口、英雄、`active_id`、逻辑频率、超时、边界与出生点。当前单挑 `active_id` 为 0 |
| `Wave` | 同关 `wave_no` 从 1 连续递增，检查单位、数量、间隔与位置边界。当前单挑只有一波一只敌人 |

`Rows` 必须有完整效果行，旧列 `damage / steal / no_crit / bonus / bonus_ticks / buff_id` 归零或 false。`Legacy` 使用旧列且禁止附加效果行。正式技能、历史 JSON、独立测试可以复用数字 ID，必须按来源分别加载。新增机制时校验失败要定位到具体配置，避免静默回退到另一种语义。

### 状态和被动的默认规则

| 规则 | 当前约定 |
|---|---|
| 刷新与叠层 | `Refresh` 续时，同周期保留进度，间隔变化重新计时。`Stack` 加层续时，满层只续时。`Replace` 移除旧实例后重建。按每层值合并属性及周期伤害 |
| 来源与到期 | `Shared` 同目标同状态共享，刷新时更新来源。`PerSource` 按来源分别计时、叠层。到期帧先结算应有的周期伤害，来源死亡后停止后续伤害 |
| 控制与免疫 | `control` 的 2 禁移、4 禁技。`tags` 与 `immune_tags` 中 1 表示控制、2 周期伤害、4 属性。状态实际生效时检查免疫。移除后按剩余实例重建掩码 |
| 驱散 | `Dispel` 按 Buff 或 Debuff 分类。`value` 为实例数，0 表示当前全部匹配项，`None` 受保护。按起效 Tick、状态 ID、来源 ID、实例序号依次处理。驱散期间新加的实例留给下次操作 |
| 被动事件 | 有实际扣血才记录 `AfterDamageTaken`、`AfterDamageDealt`。`OnKill` 需最终击杀，目标为 `Self`。`EventSource` 对受伤者指攻击者，对攻击者指受击者 |
| 血线 | `CrossBelowHP` 限受伤事件。扣血前大于等于阈值，扣血后严格低于阈值且大于 0，调度时再核对存活。持续低血量不会重复跨线 |
| 顺序与冷却 | 同一目标的效果链完成后调度。优先级数值、绑定 ID、拥有者 ID 升序。成功后先记内部冷却，再执行效果。被动不占用普通施法槽 |
| 连锁 | 默认过滤被动引起的二次伤害。允许连锁时，同一根事件中每单位每绑定最多成功一次。当前预算 64 次，超限记录根事件、单位与绑定。延迟周期效果保留来源链 |

先保存属性修饰器句柄再发送可重入回调。回调可能移除组件、重新绑定或导致死亡，继续执行前必须复核。使用原有同步行动点时保留监听顺序。被动使用独立随机流，0 和 10000 概率直接判断。

[状态组件](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/CombatStatuses.cs) · [被动定义与绑定](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/Ability/PassiveComponent.cs) · [被动调度](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/Ability/PassiveDispatcher.cs)

## 5. 性能、回放与交付

- 每 Tick、每目标和每次命中的路径优先复用已解析定义、空间索引与临时集合。检查全量扫描、反射、闭包、LINQ、临时对象和重复查表。用目标场景的耗时与分配决定优化范围。新被动按事件收集，冷却用截止 Tick。
- 表现层消费 `BattleViewBuffer`。同一渲染帧可合并位置、血量和护盾，统计量按契约累加。需要保留每次命中、每个目标或事件顺序时，设计独立的有序数据并验证高倍速表现。禁止用一帧的最后一个状态还原整段过程。
- 影响结果的新增字段需覆盖构建、定义比较、缓存、[录像指纹](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/BattleReplay.cs)与[逐 Tick 诊断](../UnityProject/Assets/GameScripts/HotFix/GameLogic/Battle/Rules/WaveBattle.cs)。仅改数值时核对配置指纹，改变规则语义或随机顺序时评估规则版本。旧输入可无损重建时保留原路径，无法兼容的录像在播放前明确拒绝。资源名称与文案不参与战斗指纹。
- 交付时给出可复现输入、改动位置、预期变化和实际证据。审查优先报告可复现的错误结算、跨局残留、生命周期问题、录像分歧与性能退化。按[测试规范](EC-Battle-Testing.md)选择验证。

### 两个决策示例

**危急护盾**使用现有能力。`Passive` 的 5101 绑定单位 1 和技能 4101。`SkillEffect` 的 410101 填 `Shield / Caster / MaxHP` 和 `ratio_bp=2000`，护盾值为施法者最大生命的 20%。绑定默认关闭。独立启用后，生命从 400/1200 降到 330/1200 时应获得 240 护盾，内部冷却为 300 Tick。

**荆棘按本次实际扣血反弹 30%** 需要扩展。现有 `HealthDamage` 供同次命中的吸血使用，表中 `Damage` 只接受 `BasicAttack`、`Flat` 和 `Attack`。应给被动执行上下文提供触发事件的有效扣血，明确取整、减伤与连锁策略，再扩展数值依据、映射和指纹。验收至少区分无盾、部分吸收、全吸收、攻击者死亡和双方反伤。
