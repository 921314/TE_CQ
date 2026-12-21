using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public sealed partial class BattleWorld
    {
        private struct Shot
        {
            public long CasterId;
            public BattlePoint Position, End;
            public SkillDefinition Skill;
            public HashSet<long> Hit;
            public int Contacts;
        }

        private struct Pending
        {
            public long At;
            public long CasterId, TargetId;
            public BattlePoint Aim;
            public SkillDefinition Skill;
            public BuffDefinition Buff;
        }

        private readonly List<Shot> shots = new List<Shot>();
        private readonly List<Pending> delayed = new List<Pending>();
        private readonly List<BattleActor> victims = new List<BattleActor>();
        public override int ProjectileCount => shots.Count;
        public override BattlePoint ProjectileAt(int index) => shots[index].Position;

        internal void Launch(BattleActor caster, BattleActor target, BattlePoint aim, SkillDefinition skill)
        {
            if (skill.Repeats > 0 && skill.RepeatDelay > 0)
            {
                int repeats = skill.Repeats;
                skill.Repeats = 0;
                for (int i = 1; i <= repeats; i++)
                    delayed.Add(new Pending { CasterId = caster.Id, TargetId = target?.Id ?? 0, Aim = aim, Skill = skill,
                        At = TickNumber + (long)i * skill.RepeatDelay });
            }
            if (skill.ProjectileSpeed > 0)
            {
                var end = aim;
                if (skill.Pierce > 0 && skill.Range > 0)
                    end = Extend(caster.Point, aim, skill.Range);
                shots.Add(new Shot { CasterId = caster.Id, Position = caster.Point, End = end, Skill = skill });
                Shots++;
                return;
            }
            if (skill.LineWidth > 0)
            {
                var end = skill.Range > 0 ? Extend(caster.Point, aim, skill.Range) : aim;
                Space.Line(caster, end, skill.LineWidth, victims);
                ApplyArea(caster, skill);
            }
            else if (skill.AreaRadius > 0)
            {
                Space.Circle(caster, aim, skill.AreaRadius, victims);
                ApplyArea(caster, skill);
            }
            else if (target != null) Impact(caster, target, skill, 100);
        }

        private static BattlePoint Extend(BattlePoint start, BattlePoint aim, int length)
        {
            double distance = Math.Sqrt(start.DistanceSquared(aim));
            if (distance == 0) return start;
            return new BattlePoint(start.X + (int)Math.Round((aim.X - start.X) * length / distance),
                start.Y + (int)Math.Round((aim.Y - start.Y) * length / distance));
        }

        private void ApplyArea(BattleActor caster, SkillDefinition skill)
        {
            for (int i = 0; i < victims.Count && caster.Alive; i++)
            {
                if (!victims[i].Alive) continue;
                AreaHits++;
                Impact(caster, victims[i], skill, 100);
            }
            victims.Clear();
        }

        private void Impact(BattleActor caster, BattleActor target, SkillDefinition skill, int percent)
        {
            if (!caster.Alive || !target.Alive || !caster.TryGet(out TimedSkillComponent slot)) return;
            if (skill.Heal > 0) slot.Heal(target, skill.Heal);
            if (skill.Shield > 0)
            {
                target.Shield = Math.Max(target.Shield, skill.Shield);
                Views?.Record(target);
            }
            if (skill.Heal == 0 && skill.Shield == 0)
            {
                int damage = slot.Damage(target, skill, percent, false);
                if (!caster.Alive) return;
                slot.Heal(caster, (int)((long)damage * skill.LifeStealPercent / 100));
            }
            if (skill.BuffTicks > 0)
            {
                Statuses(caster).Apply(caster, new BuffDefinition { Id = skill.Id, Duration = skill.BuffTicks },
                    skill.AttackBonus);
            }
            if (skill.Statuses == null || !target.Alive) return;
            foreach (var buff in skill.Statuses)
            {
                if (buff.Delay == 0) Statuses(target).Apply(caster, buff);
                else delayed.Add(new Pending { At = TickNumber + buff.Delay, CasterId = caster.Id, TargetId = target.Id, Buff = buff });
            }
        }

        private static CombatStatuses Statuses(BattleActor actor) =>
            actor.GetComponent<CombatStatuses>() ?? actor.AddComponent<CombatStatuses>();

        protected override void OnSimulationStep()
        {
            for (int i = delayed.Count - 1; i >= 0; i--)
            {
                var task = delayed[i];
                BattleActor target = null;
                bool valid = TryGetActor(task.CasterId, out var caster) && caster.Alive &&
                    (task.TargetId == 0 || TryGetActor(task.TargetId, out target) && target.Alive);
                if (valid && task.At > TickNumber) continue;
                delayed[i] = delayed[delayed.Count - 1];
                delayed.RemoveAt(delayed.Count - 1);
                if (!valid) continue;
                if (task.Buff.Id > 0) Statuses(target).Apply(caster, task.Buff);
                else Launch(caster, target, task.Aim, task.Skill);
            }

            // Stable compaction preserves impact order. Exclude already hit ids for piercing shots.
            int kept = 0;
            for (int i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                if (!TryGetActor(shot.CasterId, out var caster) || !caster.Alive) continue;
                var skill = shot.Skill;
                BattlePoint end = shot.Position.Towards(shot.End, skill.ProjectileSpeed);
                while (caster.Alive)
                {
                    var target = Space.Sweep(caster, shot.Position, end, skill.ProjectileRadius, shot.Hit);
                    if (target == null) break;
                    Collisions++;
                    if (skill.AreaRadius > 0)
                    {
                        Space.Circle(caster, target.Point, skill.AreaRadius, victims);
                        ApplyArea(caster, skill);
                    }
                    else
                    {
                        int percent = Math.Max(skill.MinimumPercent, 100 - shot.Contacts * skill.FalloffPercent);
                        Impact(caster, target, skill, percent);
                    }
                    if (++shot.Contacts > skill.Pierce) break;
                    shot.Hit ??= new HashSet<long>();
                    shot.Hit.Add(target.Id);
                }
                if (shot.Contacts > skill.Pierce || end.DistanceSquared(shot.End) == 0 || !caster.Alive) continue;
                shot.Position = end;
                shots[kept++] = shot;
            }
            shots.RemoveRange(kept, shots.Count - kept);
        }

        protected override void OnWorldClosed()
        {
            RemoveFromRoster = null;
            delayed.Clear();
            shots.Clear();
            victims.Clear();
        }
    }
}
