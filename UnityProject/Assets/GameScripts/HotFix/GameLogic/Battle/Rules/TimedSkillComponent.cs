using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public sealed class TimedSkillComponent : SkillClock
    {
        private BattleActor actor;
        private BattleWorld battle;
        private SkillDefinition primary, casting;
        private BattlePoint aim;
        private Dictionary<int, long> cooldowns;
        private DamageEvent reusableHit;
        private CureEvent reusableCure;
        private bool resolving;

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
            foreach (var buff in value.Statuses)
                if (buff.Id <= 0 || buff.Duration <= 0 || buff.Delay < 0 || buff.PeriodicDamage < 0 ||
                    (buff.PeriodicDamage > 0 && buff.Interval < 1))
                    throw new ArgumentException("Invalid status duration or interval.");
        }

        internal void PrepareForTeamBattle()
        {
            reusableHit = actor.AddChild<DamageEvent>();
            if (primary.LifeStealPercent > 0) reusableCure = actor.AddChild<CureEvent>();
        }

        public override void Awake(object initData)
        {
            actor = GetEntity<BattleActor>();
            battle = (BattleWorld)actor.Battle;
            primary = (SkillDefinition)initData;
        }

        internal bool TryCast(BattleActor target) => TryCast(target, target.Point, primary);

        internal bool TryCast(BattleActor target, BattlePoint point, SkillDefinition skill)
        {
            if (!actor.Alive || (actor.ControlMask & 4) != 0 || !Enable || TicksUntilHit > 0) return false;
            bool friendly = skill.Heal > 0 || skill.Shield > 0;
            if (target != null)
            {
                bool allied = target == actor || (actor.Team != 0 && actor.Team == target.Team);
                if (allied != friendly) return false;
            }
            else if (friendly || (skill.AreaRadius == 0 && skill.LineWidth == 0 && skill.ProjectileSpeed == 0)) return false;
            long reach = (long)skill.Range + (target?.Radius ?? 0);
            if (skill.Range > 0 && actor.Point.DistanceSquared(point) > reach * reach) return false;
            if (cooldowns != null && cooldowns.TryGetValue(skill.Id, out long next) && battle.TickNumber < next) return false;
            if (casting.Id == skill.Id && CooldownRemainingTicks > 0) return false;
            if (casting.Id != 0 && casting.Id != skill.Id && CooldownRemainingTicks > 0)
            {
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
            battle.Launch(actor, target, target?.Point ?? aim, casting);
        }

        internal int Damage(BattleActor target, SkillDefinition skill, int percent, bool periodic)
        {
            var hit = resolving ? null : reusableHit;
            hit ??= actor.AddChild<DamageEvent>();
            bool outer = !resolving;
            resolving = true;
            try
            {
                hit.Target = target;
                int amount = skill.FixedDamage + (int)Math.Ceiling(actor.Attributes.Attack.Value * skill.AttackScalePercent / 100.0);
                hit.DamageSource = periodic ? DamageSource.Buff : amount > 0 ? DamageSource.Skill : DamageSource.Attack;
                hit.Calculate(actor, amount, !periodic && !skill.DisableCrit);
                hit.DamageValue = (int)Math.Ceiling(hit.DamageValue * percent / 100.0);
                hit.Resolve(actor, actor.World);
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

        public override void OnDestroy()
        {
            base.OnDestroy();
            Entity.Destroy(reusableHit);
            Entity.Destroy(reusableCure);
        }
    }
}
