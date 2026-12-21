using System;

namespace EGamePlay.Combat
{
    public sealed partial class BattleWorld : BattleLoop
    {
        internal Action<BattleActor> RemoveFromRoster;
        protected override void OnActorRemoved(BattleActor actor) => RemoveFromRoster?.Invoke(actor);

        public BattleWorld(int seed, int ticksPerSecond = 20, bool captureViews = false, ECSNode host = null)
            : base(seed, ticksPerSecond, captureViews, host) { }

        // Existing Unity entities share the scene's EC root, including their view bindings.
        public void Attach(BattleActor actor, SkillDefinition primary)
        {
            TimedSkillComponent.Validate(primary);
            Register(actor);
            actor.AddComponent<TimedSkillComponent>(primary);
        }

        public override BattleActor Spawn(ActorStats stats, SkillDefinition skill)
        {
            if (stats.MaxHealth <= 0 || stats.Attack < 0 || stats.Defense < 0 ||
                !(stats.CriticalProbability >= 0 && stats.CriticalProbability <= 1))
                throw new ArgumentOutOfRangeException(nameof(stats));
            TimedSkillComponent.Validate(skill);
            var actor = CreateActor();
            actor.CurrentHealth.SetMaxValue(stats.MaxHealth);
            actor.CurrentHealth.Reset();
            actor.Attributes.Attack.SetBase(stats.Attack);
            actor.Attributes.Defense.SetBase(stats.Defense);
            actor.Attributes.CriticalProbability.SetBase(stats.CriticalProbability);
            actor.AddComponent<TimedSkillComponent>(skill);
            return actor;
        }

        public override bool TryCast(BattleActor caster, BattleActor target)
        {
            return CanInteract(caster, target) &&
                caster.TryGet(out TimedSkillComponent slot) && slot.TryCast(target);
        }

        public override bool TryCast(BattleActor caster, BattleActor target, SkillDefinition skill)
        {
            TimedSkillComponent.Validate(skill);
            return CanInteract(caster, target) && caster.TryGet(out TimedSkillComponent slot) &&
                slot.TryCast(target, target.Point, skill);
        }

        public override bool TryCastAt(BattleActor caster, BattlePoint point, SkillDefinition skill)
        {
            TimedSkillComponent.Validate(skill);
            return CanInteract(caster, caster) && caster.TryGet(out TimedSkillComponent slot) &&
                slot.TryCast(null, point, skill);
        }
    }
}
