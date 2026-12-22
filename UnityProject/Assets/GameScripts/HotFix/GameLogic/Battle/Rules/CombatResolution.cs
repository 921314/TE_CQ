using System;

namespace EGamePlay.Combat
{
    public enum DamageSource { Attack, Skill, Buff }

    public abstract class TargetedEvent : Entity
    {
        private Entity target;
        private bool resolving;

        // Requests can select a target. Once resolution starts every observer sees
        // the same recipient, including legacy handlers that try to redirect it.
        public Entity Target
        {
            get => target;
            set
            {
                if (!resolving) target = value;
            }
        }

        protected void ValidateTarget(BattleActor creator)
        {
            if (resolving || target == null || creator.World != World || target.World != World)
                throw new InvalidOperationException("Invalid, cross-world or reentrant combat event.");
        }

        protected void BeginResolution(BattleActor creator)
        {
            ValidateTarget(creator);
            resolving = true;
        }

        protected void EndResolution() => resolving = false;
    }

    // Keep the original action object alive throughout callbacks. A passive can
    // change DamageValue before the health change or heal before the death check.
    public class DamageEvent : TargetedEvent
    {
        public int HealthDamage { get; private set; }
        public int ShieldDamage { get; private set; }
        public int Overkill => Math.Max(0, DamageValue - ShieldDamage - HealthDamage);
        public BattleActor Source { get; private set; }
        public DamageSource DamageSource { get; set; }
        public int DamageValue { get; set; }
        public bool IsCritical { get; set; }
        private Entity calculatedFor;
        internal static int RoundDamage(double amount) =>
            amount <= 0 ? 0 : amount >= int.MaxValue ? int.MaxValue : (int)Math.Ceiling(amount);

        public void Calculate(BattleActor creator, int effectDamage, bool canCrit)
        {
            ValidateTarget(creator);
            calculatedFor = Target;
            float chance = creator.Attributes.CriticalProbability.Value;
            IsCritical = canCrit && (creator.Battle?.RollCritical(chance) ??
                World.Random.Next(10000) < (int)Math.Round((double)chance * 10000));
            if (DamageSource == DamageSource.Attack)
            {
                float attack = creator.Attributes.Attack.Value;
                float defense = Target.GetComponent<AttributeComponent>().Defense.Value;
                float coefficient = attack + defense > 0 ? attack / (attack + defense) : 0;
                DamageValue = RoundDamage(attack * coefficient);
            }
            else
            {
                DamageValue = effectDamage;
            }
            float multiplier = creator.Attributes.CauseDamage.Value;
            if (multiplier != 1f) DamageValue = RoundDamage((double)DamageValue * multiplier);
            if (IsCritical && DamageSource != DamageSource.Buff)
                DamageValue = RoundDamage(DamageValue * 1.5d);
        }

        public void Resolve(BattleActor creator, Entity context) => Resolve(creator, context, null);

        internal void Resolve(BattleActor creator, Entity context, PassiveChain origin)
        {
            if (context.World != World || (calculatedFor != null && calculatedFor != Target))
                throw new InvalidOperationException("Damage recipient changed after calculation or invalid context.");
            BeginResolution(creator);
            try { ApplyDamage(creator, context, origin); }
            finally
            {
                calculatedFor = null;
                EndResolution();
            }
        }

        private void ApplyDamage(BattleActor creator, Entity context, PassiveChain origin)
        {
            Source = creator;
            HealthDamage = ShieldDamage = 0;
            var health = Target.GetComponent<HealthPointComponent>();
            if (Target.IsDisposed || health == null || health.CheckDead()) return;
            creator.TriggerActionPoint(ActionPointType.PreCauseDamage, this);
            if (Target.IsDisposed || health.IsDisposed || health.CheckDead()) return;
            Target.GetComponent<ActionPointComponent>()?.TriggerActionPoint(ActionPointType.PreReceiveDamage, this);
            if (Target.IsDisposed || health.IsDisposed || health.CheckDead()) return;
            DamageValue = Math.Max(0, DamageValue);
            if (Target is BattleActor defender)
            {
                ShieldDamage = Math.Min(Math.Max(0, defender.Shield), DamageValue);
                defender.Shield -= ShieldDamage;
            }
            int before = health.Value;
            int maximum = health.MaxValue;
            long registeredThrough = (creator.Battle as BattleWorld)?.PassiveRegistration ?? 0;
            health.DeductForHit(DamageValue - ShieldDamage);
            int after = health.Value;
            HealthDamage = before - after;
            if (Target is BattleActor victim)
                victim.Views?.Record(victim, damage: DamageValue, critical: IsCritical);
            if (!creator.IsDisposed) creator.TriggerActionPoint(ActionPointType.PostCauseDamage, this);
            if (!Target.IsDisposed)
                Target.GetComponent<ActionPointComponent>()?.TriggerActionPoint(ActionPointType.PostReceiveDamage, this);
            if (Target.IsDisposed || health.IsDisposed) return;
            if (Target is BattleActor recipient && recipient.Battle is BattleWorld world)
            {
                // Only the lethal hit gets kill credit, after synchronous rescue callbacks.
                bool killed = after == 0 && health.CheckDead() && !recipient.Dead;
                if (health.CheckDead()) world.Retire(recipient);
                world.RecordDamage(creator, recipient, before, after, maximum, killed, origin, registeredThrough);
                return;
            }
            if (health.CheckDead())
            {
                if (Target is BattleActor dead && dead.Battle != null)
                {
                    dead.Battle.Retire(dead);
                    return;
                }
                var death = new EntityDeadEvent { DeadEntity = Target };
                Target.Publish(death);
                context.Publish(death);
            }
        }
    }

    public class CureEvent : TargetedEvent
    {
        public int CureValue { get; set; }
        public void Resolve(BattleActor creator)
        {
            BeginResolution(creator);
            try { ApplyHealing(creator); }
            finally { EndResolution(); }
        }

        private void ApplyHealing(BattleActor creator)
        {
            if (Target.IsDisposed || Target is BattleActor actor && actor.Dead) return;
            var health = Target.GetComponent<HealthPointComponent>();
            if (health == null) return;
            int before = health.Value;
            CureValue = Math.Max(0, Math.Min(CureValue, health.MaxValue - before));
            if (!health.IsFull()) health.Add(CureValue);
            if (Target is BattleActor recipient && health.Value != before)
                recipient.Views?.Record(recipient, healing: health.Value - before);
            creator.TriggerActionPoint(ActionPointType.PostGiveCure, this);
            if (!Target.IsDisposed)
                Target.GetComponent<ActionPointComponent>()?.TriggerActionPoint(ActionPointType.PostReceiveCure, this);
        }
    }
}
