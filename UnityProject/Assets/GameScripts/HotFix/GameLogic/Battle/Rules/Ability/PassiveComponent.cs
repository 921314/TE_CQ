using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public enum PassiveEvent { AfterDamageTaken, AfterDamageDealt, OnKill }
    public enum PassiveCondition { Always, CrossBelowHP }
    public enum PassiveAim { Self, EventSource }

    public sealed class PassiveSpec
    {
        public int Id { get; }
        public SkillSpec Skill { get; }
        public PassiveEvent Event { get; }
        public PassiveCondition Condition { get; }
        public int ThresholdBp { get; }
        public int ChanceBp { get; }
        public int CooldownTicks { get; }
        public int Priority { get; }
        public bool AllowTriggered { get; }

        public PassiveSpec(int id, SkillSpec skill, PassiveEvent trigger,
            PassiveCondition condition = PassiveCondition.Always, int thresholdBp = 0,
            int chanceBp = 10000, int cooldownTicks = 0, int priority = 0, bool allowTriggered = false)
        {
            if (id <= 0 || skill == null || !skill.IsPassive)
                throw new ArgumentException($"Passive {id}: expected a positive ID and a passive skill.");
            if ((uint)trigger > (uint)PassiveEvent.OnKill || trigger == PassiveEvent.OnKill && !skill.Friendly)
                throw new ArgumentException($"Passive {id}: invalid event or OnKill target.");
            if (condition == PassiveCondition.CrossBelowHP)
            {
                if (trigger != PassiveEvent.AfterDamageTaken || thresholdBp < 1 || thresholdBp > 10000)
                    throw new ArgumentException($"Passive {id}: CrossBelowHP requires AfterDamageTaken and threshold_bp 1..10000.");
            }
            else if (condition != PassiveCondition.Always || thresholdBp != 0)
                throw new ArgumentException($"Passive {id}: invalid condition or threshold_bp.");
            if (chanceBp < 0 || chanceBp > 10000 || cooldownTicks < 0)
                throw new ArgumentException($"Passive {id}: invalid chance_bp or icd_ticks.");
            Id = id;
            Skill = skill;
            Event = trigger;
            Condition = condition;
            ThresholdBp = thresholdBp;
            ChanceBp = chanceBp;
            CooldownTicks = cooldownTicks;
            Priority = priority;
            AllowTriggered = allowTriggered;
        }
    }

    // Only units with subscriptions own this component. Cooldowns are absolute ticks.
    public sealed class PassiveComponent : Component
    {
        internal sealed class Binding
        {
            public PassiveSpec Spec;
            public long Registered, ReadyAt;
            public bool Active = true;
        }

        private readonly List<Binding> bindings = new List<Binding>();
        public int Count => bindings.Count;
        internal IReadOnlyList<Binding> Bindings => bindings;

        internal bool Bind(PassiveSpec spec, long serial)
        {
            int at = 0;
            while (at < bindings.Count && bindings[at].Spec.Id < spec.Id) at++;
            if (at < bindings.Count && bindings[at].Spec.Id == spec.Id) return false;
            bindings.Insert(at, new Binding { Spec = spec, Registered = serial });
            return true;
        }

        internal bool Unbind(int id)
        {
            for (int i = 0; i < bindings.Count; i++)
            {
                if (bindings[i].Spec.Id != id) continue;
                bindings[i].Active = false;
                bindings.RemoveAt(i);
                return true;
            }
            return false;
        }

        public long CooldownRemaining(int id)
        {
            foreach (var binding in bindings)
                if (binding.Spec.Id == id)
                    return Math.Max(0, binding.ReadyAt - GetEntity<BattleActor>().Battle.TickNumber);
            return 0;
        }

        internal void InspectState(Action<long, string, long> write)
        {
            foreach (var binding in bindings)
                write(Entity.Id, $"PassiveReady[{binding.Spec.Id}]", binding.ReadyAt);
        }

        public override void OnDestroy()
        {
            foreach (var binding in bindings) binding.Active = false;
            bindings.Clear();
        }
    }
}
