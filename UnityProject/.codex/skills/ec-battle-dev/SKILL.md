---
name: ec-battle-dev
description: 针对本项目 EC 战斗与 BattleSim，分析或实现技能、Buff、被动、选敌与波次需求，定位结算和录像差异，优化大量单位战斗，审查战斗改动。适用于需要核对当前游戏规则、配置能力或模拟结果的任务。
---

# EC 战斗开发

从用户描述中选一个能复现需求的输入和一个可观察结果。例如“受击触发”要区分扣盾、实际扣血、后置救活三种时机。讨论或审查时用源码、表和已有证据回答；实施时再改动对应层并运行验证。普通玩法创意、通用伤害曲线和纯界面样式沿用各自入口。

## 按需求定位

| 任务 | 判断与操作 |
|---|---|
| 需求分析 | 分别核实纯逻辑能否执行、正式表能否表达、客户端能否呈现。对缺口给出最小扩展与一个边界用例。能力和数据归属见[开发规范](../../../../Books/EC-Battle-Development.md)。 |
| 技能开发 | 先找同类正式技能，沿施法入口、目标、命中、效果行走一遍。`seq` 决定顺序，`from_seq` 只关联本次命中较早的伤害。新增数值依据或机制时一起核对映射、执行器、定义比较和录像指纹。 |
| 配置开发 | 从[源工作簿](../../../../Configs/GameConfig/Datas/Battle.xlsx)反查 `Unit.skill_id`、`Stage.active_id`、`Passive.unit_id / skill_id` 和效果引用。先确认是改所有引用方还是只改一个技能。表结构、隔离导出和正式覆盖流程交给 [luban-dev](../luban-dev/SKILL.md)。 |
| 问题排查 | 选相同种子和输入，定位第一个出错的 Tick、单位和字段。先看映射与挂载，再看合法目标、实际扣血、触发条件、冷却和效果。逻辑值正确而画面异常时，沿 `BattleViewBuffer → BattleSession → BattleService → UI` 检查采样、事件和显示。 |
| 性能优化 | 先确定慢的是纯逻辑 Tick、状态清理还是 Unity 渲染。用相同种子、配置、数量和倍率比对修改前后。涉及范围命中时先保持目标顺序与嵌套查询隔离，再比较耗时、分配和清理后存量。 |
| 代码审查 | 从差异的正式调用入口追到结算和回收。优先核对重入时目标或组件失效、共享定义混入单位状态、顺序或随机流改变、回放漏字段。每个发现给出位置、可复现输入、预期与实际、影响和最小修复。证据不足的疑点写明如何验证。 |

## 选择扩展点

- **技能与命中。** 纯 C# 的 `Core`、`Rules` 同时被 BattleSim 和 Unity 使用。技能描述查 `SkillSpec`，几何查询查 `HitResolver / BattleSpace`，效果计算查 `EffectExecutor / CombatResolution`。字段和操作组合以 [BattleConfigMapper](../../../Assets/GameScripts/HotFix/GameLogic/Battle/Config/BattleConfigMapper.cs) 为准。例如运行时支持穿透投射物，当前表中被动载体限瞬时单体。先说明真实缺口再扩表。
- **状态与被动。** 持续属性、控制、来源和叠层由 `CombatStatuses` 持有。减伤或免死需要核对当前伤害的同步行动点。伤后响应走 `PassiveDispatcher`，全盾吸收不会产生有效扣血事件。`allow_triggered` 决定该绑定能否响应被动产生的伤害；需要阻止出站反伤连锁时，还要检查接收方绑定和根事件预算。[被动调度源码](../../../Assets/GameScripts/HotFix/GameLogic/Battle/Rules/Ability/PassiveDispatcher.cs)
- **战斗与客户端。** 表现通过快照和服务读结果，输入通过会话命令进入 Tick。涉及窗口、资源或热更程序集时组合 [tengine-dev](../tengine-dev/SKILL.md)，实际 Editor/Player 操作按 [unity-cli](../unity-cli/SKILL.md) 绑定工程并取得证据。

## 按改动验证

命令从仓库根目录执行。复用[统一验证入口](../../../../Tools/BattleSim/verify-battle.ps1)和[测试规范](../../../../Books/EC-Battle-Testing.md)。例如修改 Buff 刷新逻辑后运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy RemoteSigned -File Tools/BattleSim/verify-battle.ps1 -Category mechanics
```

规则改动从 `mechanics` 或 `--hits / --buffs / --passives` 专项着手；调表用 `config -BytesDirectory` 指向与生成类配套的候选目录；行为保持型重构补 `baseline` 和相应的逐 Tick 对照；热路径加 `performance -Units 10000`。`full` 覆盖 BattleSim 的组合用例，跨端和真机另取证。

交付时引用实际运行的 `summary.json` 或专项输出。核对种子、输入、配置指纹和对照组。退出码 3 表示版本基线漂移，说明首个差异以及是否符合本次需求；退出码 1 表示配置、执行或断言失败。缺少对应环境时列出已验证范围与缺口。正式生成目录的写入沿用项目预览及授权流程。
