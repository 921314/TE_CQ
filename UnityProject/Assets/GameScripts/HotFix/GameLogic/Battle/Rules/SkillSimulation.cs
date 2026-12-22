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
            public SkillSpec Skill;
            public HashSet<long> Hit;
            public int Contacts;
        }

        private struct Pending
        {
            public long At;
            public long CasterId, TargetId;
            public BattlePoint Aim;
            public SkillSpec Skill;
            public BuffDefinition Buff;
            public int FlatAttack;
            public PassiveChain Origin;
        }

        private readonly List<Shot> shots = new List<Shot>();
        private readonly List<Pending> legacyPending = new List<Pending>();
        private readonly List<Pending> orderedPending = new List<Pending>();
        private readonly HitResolver hits = new HitResolver();
        public override int ProjectileCount => shots.Count;
        public override BattlePoint ProjectileAt(int index) => shots[index].Position;

        internal void Launch(BattleActor caster, BattleActor target, BattlePoint aim, SkillSpec skill)
        {
            for (int i = 1; i <= skill.Repeats; i++)
            {
                Schedule(new Pending { CasterId = caster.Id, TargetId = target?.Id ?? 0, Aim = aim, Skill = skill,
                    At = TickNumber + (long)i * skill.RepeatDelay });
            }
            Deliver(caster, target, aim, skill);
        }

        // Repeated deliveries reuse the original spec without scheduling more repeats.
        private void Deliver(BattleActor caster, BattleActor target, BattlePoint aim, SkillSpec skill)
        {
            if (skill.Delivery == SkillDelivery.Instant)
            {
                hits.Resolve(this, caster, target, aim, skill);
                return;
            }

            shots.Add(new Shot
            {
                CasterId = caster.Id, Position = caster.Point, Skill = skill,
                End = skill.Pierce > 0 ? HitResolver.Endpoint(caster.Point, aim, skill.Range) : aim
            });
            Shots++;
        }

        internal void ApplyOrScheduleBuff(BattleActor caster, BattleActor target, SkillSpec skill, in EffectSpec effect)
        {
            var buff = effect.Buff;
            var origin = buff.PeriodicDamage > 0 ? passives?.Current : null;
            if (origin != null) origin.Retained = true;
            if (buff.Delay == 0)
            {
                Statuses(target).Apply(caster, buff, effect.Value, origin);
                return;
            }
            Schedule(new Pending { At = TickNumber + buff.Delay, CasterId = caster.Id,
                TargetId = target.Id, Skill = skill, Buff = buff, FlatAttack = effect.Value, Origin = origin });
        }

        private void Schedule(Pending task) =>
            (task.Skill.Legacy ? legacyPending : orderedPending).Add(task);

        private static CombatStatuses Statuses(BattleActor actor) =>
            actor.GetComponent<CombatStatuses>() ?? actor.AddComponent<CombatStatuses>();

        // V1 recordings depend on reverse traversal and swap removal. Explicit rows
        // use stable compaction so effects due together retain their sequence.
        private void ProcessPending(List<Pending> tasks, bool ordered)
        {
            int count = tasks.Count;
            int kept = 0;
            for (int n = 0; n < count; n++)
            {
                int i = ordered ? n : count - 1 - n;
                var task = tasks[i];
                BattleActor target = null;
                bool valid = TryGetActor(task.CasterId, out var caster) && caster.Alive &&
                    (task.TargetId == 0 || TryGetActor(task.TargetId, out target) && target.Alive);
                if (valid && task.At > TickNumber)
                {
                    if (ordered) tasks[kept++] = task;
                    continue;
                }
                if (!ordered)
                {
                    tasks[i] = tasks[tasks.Count - 1];
                    tasks.RemoveAt(tasks.Count - 1);
                }
                if (!valid) continue;
                if (task.Buff.Id > 0) Statuses(target).Apply(caster, task.Buff, task.FlatAttack, task.Origin);
                else Deliver(caster, target, task.Aim, task.Skill);
            }
            // Deliveries can append new tasks beyond the original count.
            if (ordered && kept < count) tasks.RemoveRange(kept, count - kept);
        }

        protected override void OnSimulationStep()
        {
            if (legacyPending.Count > 0) ProcessPending(legacyPending, ordered: false);
            if (orderedPending.Count > 0) ProcessPending(orderedPending, ordered: true);
            // Stable compaction preserves impact order across simulation ticks.
            int kept = 0;
            for (int i = 0; i < shots.Count; i++)
            {
                var shot = shots[i];
                if (!TryGetActor(shot.CasterId, out var caster) || !caster.Alive) continue;
                BattlePoint end = shot.Position.Towards(shot.End, shot.Skill.ProjectileSpeed);
                hits.Sweep(this, caster, ref shot, end);
                if (shot.Contacts > shot.Skill.Pierce || end.DistanceSquared(shot.End) == 0 || !caster.Alive) continue;
                shot.Position = end;
                shots[kept++] = shot;
            }
            shots.RemoveRange(kept, shots.Count - kept);
        }

        internal void InspectEffects(Action<long, string, long> write)
        {
            write(0, "Projectiles", shots.Count);
            foreach (var shot in shots)
            {
                write(shot.CasterId, "ShotSkill", shot.Skill.Id);
                write(shot.CasterId, "ShotX", shot.Position.X);
                write(shot.CasterId, "ShotY", shot.Position.Y);
                write(shot.CasterId, "Contacts", shot.Contacts);
            }
            write(0, "Pending", legacyPending.Count + orderedPending.Count);
            InspectPending(legacyPending, write);
            InspectPending(orderedPending, write);
        }

        private static void InspectPending(List<Pending> tasks, Action<long, string, long> write)
        {
            foreach (var effect in tasks)
            {
                write(effect.CasterId, "PendingTarget", effect.TargetId);
                write(effect.CasterId, "PendingAt", effect.At);
                write(effect.CasterId, "PendingSkill", effect.Buff.Id > 0 ? 0 : effect.Skill.Id);
                write(effect.CasterId, "PendingBuff", effect.Buff.Id);
                if (effect.Origin != null) write(effect.CasterId, "PendingRoot", effect.Origin.Id);
            }
        }

        protected override void OnWorldClosed()
        {
            RemoveFromRoster = null;
            if (attached != null)
            {
                foreach (var actor in new List<BattleActor>(attached))
                    if (!actor.Dead) ReleaseAttached(actor);
            }
            legacyPending.Clear();
            orderedPending.Clear();
            shots.Clear();
            hits.Clear();
            skills.Clear();
            passives = null;
        }
    }
}
