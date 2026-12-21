using System;

namespace EGamePlay.Combat
{
    public enum DamageSource { Attack, Skill, Buff }

    // Keep the original action object alive throughout callbacks. A passive can
    // change DamageValue before the health change or heal before the death check.
    public class DamageEvent : Entity
    {
        public int HealthDamage { get; private set; }
        public int ShieldDamage { get; private set; }
        public int Overkill => Math.Max(0, DamageValue - ShieldDamage - HealthDamage);
        public BattleActor Source { get; private set; }
        public DamageSource DamageSource { get; set; }
        public int DamageValue { get; set; }
        public bool IsCritical { get; set; }
        public Entity Target { get; set; }

        public void Calculate(BattleActor creator, int effectDamage, bool canCrit)
        {
            float chance = creator.Attributes.CriticalProbability.Value;
            IsCritical = canCrit && (creator.Battle?.RollCritical(chance) ??
                World.Random.Next(10000) < (int)Math.Round((double)chance * 10000));
            if (DamageSource == DamageSource.Attack)
            {
                float attack = creator.Attributes.Attack.Value;
                float defense = Target.GetComponent<AttributeComponent>().Defense.Value;
                float coefficient = attack + defense > 0 ? attack / (attack + defense) : 0;
                DamageValue = (int)Math.Ceiling(attack * coefficient);
            }
            else
            {
                DamageValue = effectDamage;
            }
            DamageValue = (int)Math.Ceiling(DamageValue * creator.Attributes.CauseDamage.Value);
            if (IsCritical && DamageSource != DamageSource.Buff)
                DamageValue = (int)Math.Ceiling(DamageValue * 1.5f);
        }

        public void Resolve(BattleActor creator, Entity context)
        {
            if (creator.World != World || Target.World != World || context.World != World)
                throw new InvalidOperationException("Damage cannot cross battle worlds.");

            Source = creator;
            HealthDamage = ShieldDamage = 0;
            var health = Target.GetComponent<HealthPointComponent>();
            if (Target.IsDisposed || health == null || health.CheckDead()) return;
            creator.TriggerActionPoint(ActionPointType.PreCauseDamage, this);
            if (Target.IsDisposed) return;
            Target.GetComponent<ActionPointComponent>().TriggerActionPoint(ActionPointType.PreReceiveDamage, this);
            if (Target.IsDisposed || health.CheckDead()) return;
            DamageValue = Math.Max(0, DamageValue);
            if (Target is BattleActor defender)
            {
                ShieldDamage = Math.Min(Math.Max(0, defender.Shield), DamageValue);
                defender.Shield -= ShieldDamage;
            }
            int before = health.Value;
            health.DeductForHit(DamageValue - ShieldDamage);
            HealthDamage = before - health.Value;
            if (Target is BattleActor victim)
                victim.Views?.Record(victim, damage: DamageValue, critical: IsCritical);
            if (!creator.IsDisposed) creator.TriggerActionPoint(ActionPointType.PostCauseDamage, this);
            if (!Target.IsDisposed)
                Target.GetComponent<ActionPointComponent>().TriggerActionPoint(ActionPointType.PostReceiveDamage, this);
            if (!Target.IsDisposed && health.CheckDead())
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

    public class CureEvent : Entity
    {
        public int CureValue { get; set; }
        public Entity Target { get; set; }

        public void Resolve(BattleActor creator)
        {
            if (creator.World != World || Target.World != World)
                throw new InvalidOperationException("Healing cannot cross battle worlds.");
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
                Target.GetComponent<ActionPointComponent>().TriggerActionPoint(ActionPointType.PostReceiveCure, this);
        }
    }
}
