using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public sealed partial class BattleWorld : BattleLoop
    {
        internal Action<BattleActor> RemoveFromRoster;
        private HashSet<BattleActor> attached;
        private readonly Dictionary<int, List<SkillSpec>> skills = new Dictionary<int, List<SkillSpec>>();

        public SkillSpec PrepareSkill(SkillDefinition definition)
        {
            if (skills.TryGetValue(definition.Id, out var variants))
            {
                foreach (var spec in variants)
                    if (spec.Matches(definition)) return spec;
            }
            var compiled = SkillSpec.FromLegacy(definition);
            if (variants == null) skills.Add(definition.Id, variants = new List<SkillSpec>(1));
            variants.Add(compiled);
            return compiled;
        }

        protected override void OnActorRemoved(BattleActor actor)
        {
            if (!actor.Dead) attached?.Remove(actor);
            RemoveFromRoster?.Invoke(actor);
        }

        protected override void ReleaseRetired(BattleActor actor)
        {
            if (attached == null || !attached.Remove(actor))
            {
                base.ReleaseRetired(actor);
                return;
            }
            ReleaseAttached(actor);
        }

        private void ReleaseAttached(BattleActor actor)
        {
            actor.RemoveComponent<PassiveComponent>();
            actor.RemoveComponent<CombatStatuses>();
            actor.RemoveComponent<TimedSkillComponent>();
            Detach(actor);
            if (!actor.Dead) actor.Unregistered = false;
        }

        public BattleWorld(int seed, int ticksPerSecond = 20, bool captureViews = false, ECSNode host = null)
            : base(seed, ticksPerSecond, captureViews, host)
        {
            passiveSeed = seed ^ 0x167a3b91;
            if (passiveSeed == 0) passiveSeed = 1;
        }

        // Existing Unity entities share the scene's EC root, including their view bindings.
        public void Attach(BattleActor actor, SkillDefinition primary)
        {
            var prepared = PrepareSkill(primary);
            if (actor.HasComponent<TimedSkillComponent>() || actor.HasComponent<CombatStatuses>() ||
                actor.HasComponent<PassiveComponent>())
                throw new InvalidOperationException("Actor already has battle-owned components.");
            Register(actor);
            try
            {
                actor.AddComponent<TimedSkillComponent>(prepared);
                attached ??= new HashSet<BattleActor>();
                attached.Add(actor);
            }
            catch
            {
                Detach(actor);
                Space.RemoveDead();
                actor.Unregistered = false;
                throw;
            }
        }

        public override BattleActor Spawn(ActorStats stats, SkillDefinition skill) =>
            SpawnWithSkill(stats, PrepareSkill(skill));

        public BattleActor SpawnWithSkill(ActorStats stats, SkillSpec skill)
        {
            if (skill == null) throw new ArgumentNullException(nameof(skill));
            if (skill.IsPassive) throw new ArgumentException("A passive cannot occupy the primary slot.", nameof(skill));
            if (stats.MaxHealth <= 0 || stats.Attack < 0 || stats.Defense < 0 ||
                !(stats.CriticalProbability >= 0 && stats.CriticalProbability <= 1))
                throw new ArgumentOutOfRangeException(nameof(stats));
            var actor = CreateActor();
            try
            {
                // Initial state is sampled by the session after spatial placement.
                actor.Views = null;
                actor.CurrentHealth.SetMaxValue(stats.MaxHealth);
                actor.CurrentHealth.Reset();
                actor.Attributes.Attack.SetBase(stats.Attack);
                actor.Attributes.Defense.SetBase(stats.Defense);
                actor.Attributes.CriticalProbability.SetBase(stats.CriticalProbability);
                actor.AddComponent<TimedSkillComponent>(skill);
                actor.Views = Views;
                return actor;
            }
            catch
            {
                Entity.Destroy(actor);
                Space.RemoveDead();
                throw;
            }
        }

        public override bool TryCast(BattleActor caster, BattleActor target)
        {
            return CanInteract(caster, target) &&
                caster.TryGet(out TimedSkillComponent slot) && slot.TryCast(target);
        }

        public override bool TryCast(BattleActor caster, BattleActor target, SkillDefinition skill) =>
            TryCastSpec(caster, target, PrepareSkill(skill));

        public bool TryCastSpec(BattleActor caster, BattleActor target, SkillSpec skill)
        {
            if (skill == null) throw new ArgumentNullException(nameof(skill));
            return CanInteract(caster, target) && caster.TryGet(out TimedSkillComponent slot) &&
                slot.TryCast(target, target.Point, skill);
        }

        public override bool TryCastAt(BattleActor caster, BattlePoint point, SkillDefinition skill) =>
            TryCastAtSpec(caster, point, PrepareSkill(skill));

        public bool TryCastAtSpec(BattleActor caster, BattlePoint point, SkillSpec skill)
        {
            if (skill == null) throw new ArgumentNullException(nameof(skill));
            return CanInteract(caster, caster) && caster.TryGet(out TimedSkillComponent slot) &&
                slot.TryCast(null, point, skill);
        }
    }
}
