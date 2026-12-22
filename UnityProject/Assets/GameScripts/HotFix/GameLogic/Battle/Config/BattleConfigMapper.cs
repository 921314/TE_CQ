using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using EGamePlay.Combat;
using GameConfig;
using GameConfig.battle;

namespace GameLogic
{
    public static class BattleConfigMapper
    {
        public const int Waves = 1;
        public const int Duel = 2;

        public static BattleMode ModeFor(int stageId) => stageId == Duel ? BattleMode.Duel : BattleMode.Waves;

        public static BattleSetup Read(Tables tables, int stageId)
        {
            var stage = tables.TbBattleStage.GetOrDefault(stageId)
                ?? throw new InvalidDataException($"Stage {stageId} does not exist.");
            if (stage.TickRate <= 0 || stage.MaxTicks <= 0 || stage.HalfWidth <= 0 || stage.HalfHeight <= 0 ||
                Math.Abs((long)stage.StartX) > stage.HalfWidth || Math.Abs((long)stage.StartY) > stage.HalfHeight)
                throw new InvalidDataException($"Stage {stageId}: invalid clock, arena or start position.");

            var skills = ReadSkills(tables);
            var passives = ReadPassives(tables, skills);
            var setup = new BattleSetup
            {
                StageId = stageId,
                Mode = ModeFor(stageId),
                TickRate = stage.TickRate, MaxTicks = stage.MaxTicks,
                HalfWidth = stage.HalfWidth, HalfHeight = stage.HalfHeight,
                Start = new BattlePoint(stage.StartX, stage.StartY),
                Hero = ReadUnit(tables, skills, passives, stage.HeroId)
            };
            if (setup.Mode == BattleMode.Waves)
            {
                if (!skills.TryGetValue(stage.ActiveId, out var active))
                    throw new InvalidDataException($"Stage {stageId}.active_id: missing Skill {stage.ActiveId}.");
                if (tables.TbBattleSkill.Get(stage.ActiveId).Kind != "Active" ||
                    active.AreaRadius <= 0 || active.Id == setup.Hero.Attack.Id)
                    throw new InvalidDataException($"Skill {active.Id}: expected a distinct area attack.");
                setup.ActiveSpec = active;
                setup.ActiveName = tables.TbBattleSkill.Get(active.Id).Name;
            }
            foreach (var row in tables.TbBattleWave.DataList.Where(w => w.StageId == stageId).OrderBy(w => w.WaveNo))
            {
                if (row.WaveNo != setup.Waves.Count + 1 || row.Count <= 0 || row.GapTicks < 0 ||
                    row.SpawnX < 0 || row.SpawnX > stage.HalfWidth || row.MinY < -stage.HalfHeight ||
                    row.MaxY > stage.HalfHeight || row.MinY > row.MaxY)
                    throw new InvalidDataException($"Wave {row.Id}: check sequence, count, delay and spawn bounds.");
                setup.Waves.Add(new WaveSetup
                {
                    Enemy = ReadUnit(tables, skills, passives, row.EnemyId), Count = row.Count, GapTicks = row.GapTicks,
                    SpawnX = row.SpawnX, MinY = row.MinY, MaxY = row.MaxY
                });
                setup.MaxEnemies = Math.Max(setup.MaxEnemies, row.Count);
            }
            if (setup.Waves.Count == 0 || (setup.Mode == BattleMode.Duel &&
                (stage.ActiveId != 0 || setup.Waves.Count != 1 || setup.MaxEnemies != 1)))
                throw new InvalidDataException($"Stage {stageId}: missing waves or invalid duel composition.");
            return setup;
        }

        private static Dictionary<int, List<PassiveSpec>> ReadPassives(Tables tables, Dictionary<int, SkillSpec> skills)
        {
            var result = new Dictionary<int, List<PassiveSpec>>();
            foreach (var row in tables.TbBattlePassive.DataList)
            {
                string source = $"Passive {row.Id} -> Unit {row.UnitId}, Skill {row.SkillId}";
                if (row.UnitId_Ref == null || row.UnitId <= 0)
                    throw new InvalidDataException($"{source}: invalid unit_id.");
                if (!skills.TryGetValue(row.SkillId, out var skill) || !skill.IsPassive)
                    throw new InvalidDataException($"{source}: skill_id requires kind=Passive.");
                var trigger = row.TriggerEvent switch
                {
                    "AfterDamageTaken" => PassiveEvent.AfterDamageTaken,
                    "AfterDamageDealt" => PassiveEvent.AfterDamageDealt,
                    "OnKill" => PassiveEvent.OnKill,
                    _ => throw new InvalidDataException($"{source}: unknown trigger_event '{row.TriggerEvent}'.")
                };
                var condition = row.Condition switch
                {
                    "Always" => PassiveCondition.Always,
                    "CrossBelowHP" => PassiveCondition.CrossBelowHP,
                    _ => throw new InvalidDataException($"{source}: unknown condition '{row.Condition}'.")
                };
                PassiveSpec spec;
                try
                {
                    spec = new PassiveSpec(row.Id, skill, trigger, condition, row.ThresholdBp,
                        row.ChanceBp, row.IcdTicks, row.Priority, row.AllowTriggered);
                }
                catch (ArgumentException e)
                {
                    throw new InvalidDataException($"{source}: {e.Message}", e);
                }
                if (!row.Enabled) continue;
                if (!result.TryGetValue(row.UnitId, out var group))
                    result.Add(row.UnitId, group = new List<PassiveSpec>());
                group.Add(spec);
            }
            return result;
        }

        private static FighterSetup ReadUnit(Tables tables, Dictionary<int, SkillSpec> skills,
            Dictionary<int, List<PassiveSpec>> passives, int id)
        {
            var row = tables.TbBattleUnit.GetOrDefault(id)
                ?? throw new InvalidDataException($"Unit {id} does not exist.");
            if (id <= 0 || row.Hp <= 0 || row.Attack < 0 || row.Defense < 0 ||
                !(row.Crit >= 0 && row.Crit <= 1) || row.Speed <= 0 || row.Radius <= 0 ||
                string.IsNullOrWhiteSpace(row.Prefab) || row.ScalePct <= 0)
                throw new InvalidDataException($"Unit {id}: invalid stats, movement or prefab.");
            if (!skills.TryGetValue(row.SkillId, out var attack))
                throw new InvalidDataException($"Unit {id}.skill_id: missing Skill {row.SkillId}.");
            if (tables.TbBattleSkill.Get(row.SkillId).Kind != "Basic")
                throw new InvalidDataException($"Unit {id}.skill_id -> Skill {row.SkillId}: expected kind=Basic.");
            if (attack.Range <= 0) throw new InvalidDataException($"Unit {id}: attack requires positive reach.");
            var setup = new FighterSetup
            {
                Stats = new ActorStats { MaxHealth = row.Hp, Attack = row.Attack, Defense = row.Defense,
                    CriticalProbability = row.Crit },
                AttackSpec = attack, Speed = row.Speed, Radius = row.Radius,
                Prefab = row.Prefab, Scale = row.ScalePct * 0.01f
            };
            if (passives.TryGetValue(id, out var bindings)) setup.SetPassives(bindings.ToArray());
            return setup;
        }

        private static Dictionary<int, SkillSpec> ReadSkills(Tables tables)
        {
            foreach (var buff in tables.TbBattleBuff.DataList) ValidateBuffRow(buff);
            var rows = tables.TbBattleSkillEffect.DataList;
            foreach (var effect in rows)
            {
                if (effect.Id <= 0 || effect.SkillId_Ref == null)
                    throw new InvalidDataException($"SkillEffect {effect.Id}: invalid id or skill_id {effect.SkillId}.");
            }
            var bySkill = rows.ToLookup(e => e.SkillId);
            var result = new Dictionary<int, SkillSpec>();
            foreach (var row in tables.TbBattleSkill.DataList)
            {
                bool passive = row.Kind == "Passive";
                if (passive)
                {
                    if (row.EffectMode != "Rows" || row.Delay != 0 || row.Cooldown != 0 || row.Reach != 0 ||
                        row.Area != 0 || (row.Aim != "Self" && row.Aim != "EventSource"))
                        throw new InvalidDataException($"Skill {row.Id}: Passive requires Rows, zero delay/cooldown/reach/area and aim=Self or EventSource.");
                }
                else if (!(row.Kind == "Basic" && row.Aim == "EnemyUnit" || row.Kind == "Active" && row.Aim == "EnemyPoint"))
                    throw new InvalidDataException($"Skill {row.Id}: incompatible kind={row.Kind} and aim={row.Aim}.");
                var delivery = new SkillDefinition
                {
                    Id = row.Id, HitDelayTicks = row.Delay, CooldownTicks = row.Cooldown,
                    Range = row.Reach, AreaRadius = row.Area
                };
                try
                {
                    switch (row.EffectMode)
                    {
                        case "Legacy":
                            if (bySkill.Contains(row.Id))
                                throw new InvalidDataException($"Skill {row.Id}.effect_mode Legacy conflicts with SkillEffect {bySkill[row.Id].First().Id}.");
                            delivery.FixedDamage = row.Damage;
                            delivery.LifeStealPercent = row.Steal;
                            delivery.DisableCrit = row.NoCrit;
                            delivery.AttackBonus = row.Bonus;
                            delivery.BuffTicks = row.BonusTicks;
                            if (row.BuffId != 0)
                            {
                                var buff = ReadBuff(tables, row.BuffId, $"Skill {row.Id}", out int flat);
                                if (flat != 0)
                                    throw new InvalidDataException($"Skill {row.Id}.buff_id: Buff {row.BuffId}.attack_flat requires Rows.");
                                delivery.Statuses = new[] { buff };
                            }
                            result.Add(row.Id, SkillSpec.FromLegacy(delivery));
                            break;
                        case "Rows":
                            if (row.Damage != 0 || row.Steal != 0 || row.NoCrit || row.Bonus != 0 ||
                                row.BonusTicks != 0 || row.BuffId != 0)
                                throw new InvalidDataException($"Skill {row.Id}.effect_mode Rows requires empty damage, steal, no_crit, bonus, bonus_ticks and buff_id.");
                            if (!bySkill.Contains(row.Id))
                                throw new InvalidDataException($"Skill {row.Id}.effect_mode Rows has no SkillEffect rows.");
                            var effects = ReadEffects(tables, bySkill[row.Id]);
                            result.Add(row.Id, passive
                                ? SkillSpec.Passive(row.Id, row.Aim == "Self" ? PassiveAim.Self : PassiveAim.EventSource, effects)
                                : SkillSpec.Compose(delivery, false, effects));
                            break;
                        default:
                            throw new InvalidDataException($"Skill {row.Id}.effect_mode: expected Legacy or Rows, got '{row.EffectMode}'.");
                    }
                }
                catch (ArgumentException e)
                {
                    throw new InvalidDataException($"Skill {row.Id}: {e.Message}", e);
                }
            }
            return result;
        }

        private static EffectSpec[] ReadEffects(Tables tables, IEnumerable<BattleSkillEffect> rows)
        {
            var bySequence = new Dictionary<int, EffectSpec>();
            foreach (var row in rows)
            {
                string source = $"Skill {row.SkillId} -> SkillEffect {row.Id}";
                if (row.Seq <= 0 || bySequence.ContainsKey(row.Seq))
                    throw new InvalidDataException($"{source}.seq: duplicate or nonpositive sequence {row.Seq}.");
                bySequence.Add(row.Seq, ReadEffect(tables, row, source));
            }
            foreach (var row in rows)
            {
                if (row.Op == "LifeSteal" && (row.FromSeq >= row.Seq ||
                    !bySequence.TryGetValue(row.FromSeq, out var damage) || damage.Type != EffectType.Damage))
                    throw new InvalidDataException($"Skill {row.SkillId} -> SkillEffect {row.Id}.from_seq: {row.FromSeq} must reference an earlier Damage for this skill.");
            }
            return bySequence.Values.ToArray();
        }

        // The current Unit and Stage slots both target enemies. Self-benefits use Caster.
        private static EffectSpec ReadEffect(Tables tables, BattleSkillEffect row, string source)
        {
            if (row.Recipient != "Hit" && row.Recipient != "Caster")
                throw new InvalidDataException($"{source}.recipient: expected Hit or Caster.");
            var target = row.Recipient == "Hit" ? EffectRecipient.Hit : EffectRecipient.Caster;
            if (row.SkillId_Ref.Aim == "Self" && row.Op == "Damage")
                throw new InvalidDataException($"{source}.op: Damage requires an enemy, got aim=Self.");
            var dispel = ReadDispelType(row.DispelType, source);
            if ((row.Op == "Dispel") != (dispel != DispelType.None))
                throw new InvalidDataException($"{source}.dispel_type: Dispel requires Buff or Debuff, other effects require None.");
            if (row.Crit && row.Op != "Damage" || row.BuffId != 0 && row.Op != "ApplyBuff" ||
                row.FromSeq != 0 && row.Op != "LifeSteal")
                throw new InvalidDataException($"{source}: incompatible crit, buff_id or from_seq for {row.Op}.");
            int seq = row.Seq, value = row.Value, ratio = row.RatioBp;
            if (value < 0 || ratio < 0)
                throw new InvalidDataException($"{source}: value and ratio_bp must be nonnegative.");
            switch (row.Op)
            {
                case "Damage" when target == EffectRecipient.Hit:
                    if (row.Basis == "BasicAttack" && value == 0 && ratio == 0)
                        return EffectSpec.BasicAttack(seq, row.Crit);
                    if (row.Basis == "Flat" && ratio == 0 || row.Basis == "Attack" && ratio > 0)
                        return EffectSpec.Damage(seq, value, ratio, row.Crit);
                    break;
                case "LifeSteal" when target == EffectRecipient.Caster:
                    if (row.Basis == "HealthDamage" && value == 0 && ratio <= 10000)
                        return EffectSpec.LifeSteal(seq, row.FromSeq, ratio);
                    break;
                case "ApplyBuff" when row.Basis == "None" && value == 0 && ratio == 0:
                    var buff = ReadBuff(tables, row.BuffId, source, out int flat);
                    return EffectSpec.ApplyBuff(seq, buff, target, flat);
                case "Dispel" when row.Basis == "None" && ratio == 0:
                    return EffectSpec.Dispel(seq, dispel, value, target);
                case "Heal" when target == EffectRecipient.Caster:
                    if (row.Basis == "Flat" && ratio == 0) return EffectSpec.Heal(seq, value, target);
                    break;
                case "Shield" when target == EffectRecipient.Caster:
                    if (row.Basis == "Flat" && ratio == 0) return EffectSpec.Shield(seq, value, target);
                    if (row.Basis == "MaxHP" && value == 0) return EffectSpec.MaxHealthShield(seq, ratio, target);
                    break;
            }
            throw new InvalidDataException($"{source}: invalid op={row.Op}, recipient={row.Recipient}, basis={row.Basis}, value={value}, ratio_bp={ratio}.");
        }

        private static DispelType ReadDispelType(string value, string source) => value switch
        {
            "None" => DispelType.None,
            "Buff" => DispelType.Buff,
            "Debuff" => DispelType.Debuff,
            _ => throw new InvalidDataException($"{source}.dispel_type: unknown value '{value}'.")
        };

        private static void ValidateBuffRow(BattleBuff row)
        {
            int id = row.Id;
            if (row.Id <= 0 || (row.Control & ~6) != 0 || row.Duration <= 0 || row.Delay < 0 ||
                row.Dot < 0 || row.Interval < 0 || row.Dot > 0 && row.Interval == 0 ||
                row.AttackFlat != 0 && row.AttackPct != 0)
                throw new InvalidDataException($"Buff {id}: check duration, control, delay, dot, interval and attack_flat/attack_pct.");
            if (row.StackPolicy != "Refresh" && row.StackPolicy != "Stack" && row.StackPolicy != "Replace")
                throw new InvalidDataException($"Buff {id}.stack_policy: unknown value '{row.StackPolicy}'.");
            if (row.MaxStacks < 1 || (row.StackPolicy != "Stack" && row.MaxStacks != 1))
                throw new InvalidDataException($"Buff {id}.max_stacks: expected a positive limit for Stack and 1 otherwise.");
            if (row.SourceScope != "Shared" && row.SourceScope != "PerSource")
                throw new InvalidDataException($"Buff {id}.source_scope: unknown value '{row.SourceScope}'.");
            const int known = (int)(BuffTag.Control | BuffTag.PeriodicDamage | BuffTag.Attribute);
            if (((row.Tags | row.ImmuneTags) & ~known) != 0)
                throw new InvalidDataException($"Buff {id}.tags/immune_tags: unknown flag.");
            ReadDispelType(row.DispelType, $"Buff {id}");
        }

        private static BuffDefinition ReadBuff(Tables tables, int id, string source, out int flat)
        {
            var row = tables.TbBattleBuff.GetOrDefault(id)
                ?? throw new InvalidDataException($"{source}.buff_id: missing Buff {id}.");
            flat = row.AttackFlat;
            return new BuffDefinition
            {
                Id = row.Id, Duration = row.Duration, Control = row.Control, AttackPercent = row.AttackPct,
                SpeedPercent = row.SpeedPct, DamagePercent = row.DamagePct, Interval = row.Interval,
                PeriodicDamage = row.Dot, Delay = row.Delay,
                StackPolicy = row.StackPolicy switch
                {
                    "Stack" => BuffStackPolicy.Stack,
                    "Replace" => BuffStackPolicy.Replace,
                    _ => BuffStackPolicy.Refresh
                },
                MaxStacks = row.MaxStacks,
                SourceScope = row.SourceScope == "Shared" ? BuffSourceScope.Shared : BuffSourceScope.PerSource,
                Tags = (BuffTag)row.Tags, ImmuneTags = (BuffTag)row.ImmuneTags,
                DispelType = ReadDispelType(row.DispelType, $"Buff {id}")
            };
        }
    }
}
