using System;
using System.IO;
using System.Linq;
using EGamePlay.Combat;
using GameConfig;

namespace GameLogic
{
    public static class BattleConfigMapper
    {
        public const int Waves = 1;
        public const int Duel = 2;

        public static BattleSetup Read(Tables tables, int stageId)
        {
            var stage = tables.TbBattleStage.GetOrDefault(stageId)
                ?? throw new InvalidDataException($"Stage {stageId} does not exist.");
            if (stage.TickRate <= 0 || stage.MaxTicks <= 0 || stage.HalfWidth <= 0 || stage.HalfHeight <= 0 ||
                Math.Abs((long)stage.StartX) > stage.HalfWidth || Math.Abs((long)stage.StartY) > stage.HalfHeight)
                throw new InvalidDataException($"Stage {stageId}: invalid clock, arena or start position.");

            var setup = new BattleSetup
            {
                TickRate = stage.TickRate, MaxTicks = stage.MaxTicks,
                HalfWidth = stage.HalfWidth, HalfHeight = stage.HalfHeight,
                Start = new BattlePoint(stage.StartX, stage.StartY),
                Hero = ReadUnit(tables, stage.HeroId)
            };
            if (stageId != Duel)
            {
                var active = ReadSkill(tables, stage.ActiveId);
                if (active.AreaRadius <= 0 || active.Id == setup.Hero.Attack.Id)
                    throw new InvalidDataException($"Skill {active.Id}: expected a distinct area attack.");
                setup.ActiveSkill = active;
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
                    Enemy = ReadUnit(tables, row.EnemyId), Count = row.Count, GapTicks = row.GapTicks,
                    SpawnX = row.SpawnX, MinY = row.MinY, MaxY = row.MaxY
                });
                setup.MaxEnemies = Math.Max(setup.MaxEnemies, row.Count);
            }
            if (setup.Waves.Count == 0 || (stageId == Duel &&
                (stage.ActiveId != 0 || setup.Waves.Count != 1 || setup.MaxEnemies != 1)))
                throw new InvalidDataException($"Stage {stageId}: missing waves or invalid duel composition.");
            return setup;
        }

        private static FighterSetup ReadUnit(Tables tables, int id)
        {
            var row = tables.TbBattleUnit.GetOrDefault(id)
                ?? throw new InvalidDataException($"Unit {id} does not exist.");
            if (id <= 0 || row.Hp <= 0 || row.Attack < 0 || row.Defense < 0 ||
                !(row.Crit >= 0 && row.Crit <= 1) || row.Speed <= 0 || row.Radius <= 0 ||
                string.IsNullOrWhiteSpace(row.Prefab) || row.ScalePct <= 0)
                throw new InvalidDataException($"Unit {id}: invalid stats, movement or prefab.");
            var attack = ReadSkill(tables, row.SkillId);
            if (attack.Range <= 0) throw new InvalidDataException($"Unit {id}: attack requires positive reach.");
            return new FighterSetup
            {
                Stats = new ActorStats { MaxHealth = row.Hp, Attack = row.Attack, Defense = row.Defense,
                    CriticalProbability = row.Crit },
                Attack = attack, Speed = row.Speed, Radius = row.Radius,
                Prefab = row.Prefab, Scale = row.ScalePct * 0.01f
            };
        }

        private static SkillDefinition ReadSkill(Tables tables, int id)
        {
            var row = tables.TbBattleSkill.GetOrDefault(id)
                ?? throw new InvalidDataException($"Skill {id} does not exist.");
            var skill = new SkillDefinition
            {
                Id = id, HitDelayTicks = row.Delay, CooldownTicks = row.Cooldown,
                FixedDamage = row.Damage, Range = row.Reach, AreaRadius = row.Area,
                LifeStealPercent = row.Steal, DisableCrit = row.NoCrit,
                AttackBonus = row.Bonus, BuffTicks = row.BonusTicks
            };
            if (row.BuffId != 0)
            {
                var buff = tables.TbBattleBuff.GetOrDefault(row.BuffId)
                    ?? throw new InvalidDataException($"Skill {id}: missing buff {row.BuffId}.");
                if ((buff.Control & ~6) != 0) throw new InvalidDataException($"Buff {buff.Id}: unknown control flags.");
                skill.Statuses = new[]
                {
                    new BuffDefinition
                    {
                        Id = buff.Id, Duration = buff.Duration, Control = buff.Control,
                        AttackPercent = buff.AttackPct, SpeedPercent = buff.SpeedPct,
                        DamagePercent = buff.DamagePct, Interval = buff.Interval,
                        PeriodicDamage = buff.Dot, Delay = buff.Delay
                    }
                };
            }
            try { TimedSkillComponent.Validate(skill); }
            catch (ArgumentException e) { throw new InvalidDataException($"Skill {id}: {e.Message}", e); }
            return skill;
        }
    }
}
