using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public sealed class TimedSkillComponent : SkillClock
    {
        private BattleActor actor;
        private BattleWorld battle;
        private SkillSpec primary, casting;
        private BattlePoint aim;
        private Dictionary<int, long> cooldowns;
        private DamageEvent reusableHit;
        private CureEvent reusableCure;
        private bool resolving;
        internal Action<SkillSpec, BattlePoint> Released;

        public static void Validate(SkillDefinition value)
        {
            if (value.Id <= 0 || value.HitDelayTicks < 1 || value.CooldownTicks < value.HitDelayTicks ||
                value.FixedDamage < 0 || value.LifeStealPercent < 0 || value.LifeStealPercent > 100 ||
                value.AttackBonus < 0 || value.BuffTicks < 0 || (value.AttackBonus > 0) != (value.BuffTicks > 0) ||
                value.ProjectileSpeed < 0 || value.ProjectileRadius < 0 || value.AreaRadius < 0 || value.Range < 0 ||
                value.Pierce < 0 || value.Heal < 0 || value.Shield < 0 || value.LineWidth < 0 ||
                value.Repeats < 0 || value.RepeatDelay < 0 || (value.Repeats > 0 && value.RepeatDelay < 1) ||
                value.FalloffPercent < 0 || value.FalloffPercent > 100 || value.MinimumPercent < 0 || value.MinimumPercent > 100)
                throw new ArgumentException("Invalid skill timing, damage, healing or targeting.");
            if ((value.Heal > 0 || value.Shield > 0) &&
                (value.ProjectileSpeed > 0 || value.AreaRadius > 0 || value.LineWidth > 0))
                throw new ArgumentException("Allied effects require an explicit unit target.");
            if (value.Statuses == null) return;
            foreach (var buff in value.Statuses) ValidateBuff(buff);
        }

        internal static void ValidateBuff(BuffDefinition buff)
        {
            if (buff.Id <= 0 || buff.Duration <= 0 || buff.Delay < 0 || buff.PeriodicDamage < 0 ||
                (buff.PeriodicDamage > 0 && buff.Interval < 1))
                throw new ArgumentException("Invalid status duration or interval.");
            if ((uint)buff.StackPolicy > (uint)BuffStackPolicy.Replace ||
                (buff.StackPolicy == BuffStackPolicy.Stack ? buff.MaxStacks < 1 : buff.MaxStacks < 0 || buff.MaxStacks > 1))
                throw new ArgumentException($"Buff {buff.Id}: invalid stack_policy or max_stacks.");
            const BuffTag known = BuffTag.Control | BuffTag.PeriodicDamage | BuffTag.Attribute;
            if ((uint)buff.SourceScope > (uint)BuffSourceScope.PerSource ||
                (uint)buff.DispelType > (uint)DispelType.Debuff || ((buff.Tags | buff.ImmuneTags) & ~known) != 0)
                throw new ArgumentException($"Buff {buff.Id}: invalid source_scope, dispel_type, tags or immune_tags.");
        }

        internal void PrepareForTeamBattle()
        {
            reusableHit = actor.AddChild<DamageEvent>();
            if (primary.NeedsCure) reusableCure = actor.AddChild<CureEvent>();
        }

        public override void Awake(object initData)
        {
            actor = GetEntity<BattleActor>();
            battle = (BattleWorld)actor.Battle;
            primary = initData as SkillSpec ?? battle.PrepareSkill((SkillDefinition)initData);
        }

        internal bool TryCast(BattleActor target) => TryCast(target, target.Point, primary);

        internal bool TryCast(BattleActor target, BattlePoint point, SkillSpec skill)
        {
            if (skill.IsPassive || !actor.Alive || (actor.ControlMask & 4) != 0 || !Enable || TicksUntilHit > 0) return false;
            bool canAim = target == null
                ? TargetSystem.CanAimAtPoint(actor.Point, point, skill)
                : TargetSystem.CanAimAtUnit(actor, target, skill);
            if (!canAim) return false;
            if (cooldowns != null && cooldowns.TryGetValue(skill.Id, out long next) && battle.TickNumber < next) return false;
            if (casting != null && CooldownRemainingTicks > 0)
            {
                if (casting.Id == skill.Id) return false;
                cooldowns ??= new Dictionary<int, long>();
                cooldowns[casting.Id] = battle.TickNumber + CooldownRemainingTicks;
            }
            if (!StartCast(target, skill.HitDelayTicks, skill.CooldownTicks)) return false;
            casting = skill;
            aim = point;
            actor.Views?.Record(actor, skill: skill.Id, target: target?.Id ?? 0);
            return true;
        }

        protected override void OnHit(BattleActor target)
        {
            if (!actor.Alive || (actor.ControlMask & 4) != 0) return;
            var point = target?.Point ?? aim;
            var released = casting;
            battle.Launch(actor, target, point, released);
            Released?.Invoke(released, point);
        }

        internal int ResolveDamage(BattleActor target, DamageSource source, int amount, bool canCrit, int percent,
            PassiveChain origin = null)
        {
            var hit = resolving ? null : reusableHit;
            hit ??= actor.AddChild<DamageEvent>();
            bool outer = !resolving;
            resolving = true;
            try
            {
                hit.Target = target;
                hit.DamageSource = source;
                hit.Calculate(actor, amount, canCrit);
                hit.DamageValue = DamageEvent.RoundDamage((long)hit.DamageValue * percent / 100.0);
                hit.Resolve(actor, actor.World, origin);
                return hit.HealthDamage;
            }
            finally
            {
                if (hit == reusableHit) hit.Target = null;
                else Entity.Destroy(hit);
                if (outer) resolving = false;
            }
        }

        internal void Heal(BattleActor target, int amount)
        {
            if (!target.Alive || amount <= 0) return;
            var cure = reusableCure != null && reusableCure.Target == null ? reusableCure : actor.AddChild<CureEvent>();
            try
            {
                cure.Target = target;
                cure.CureValue = amount;
                cure.Resolve(actor);
            }
            finally
            {
                if (cure == reusableCure) cure.Target = null;
                else Entity.Destroy(cure);
            }
        }

        internal void InspectState(Action<long, string, long> write)
        {
            write(actor.Id, "Skill", casting?.Id ?? 0);
            write(actor.Id, "Windup", TicksUntilHit);
            write(actor.Id, "Cooldown", CooldownRemainingTicks);
            if (cooldowns == null) return;
            var ids = new List<int>(cooldowns.Keys);
            ids.Sort();
            foreach (int id in ids) write(actor.Id, $"CooldownEnd[{id}]", cooldowns[id]);
        }

        public override void OnDestroy()
        {
            base.OnDestroy();
            Released = null;
            primary = casting = null;
            Entity.Destroy(reusableHit);
            Entity.Destroy(reusableCure);
        }
    }
}
