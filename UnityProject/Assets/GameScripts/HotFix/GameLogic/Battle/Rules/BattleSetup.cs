using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // A match owns these values. No generated table objects are held by the simulation.
    public sealed class BattleSetup
    {
        public int StageId;
        public BattleMode Mode;
        public int TickRate, MaxTicks, HalfWidth, HalfHeight;
        public BattlePoint Start;
        public FighterSetup Hero;
        public SkillDefinition ActiveSkill;
        private SkillSpec active;
        public SkillSpec ActiveSpec
        {
            get => ActiveSkill.Id == 0 ? null : SkillSpec.Resolve(ActiveSkill, ref active);
            set
            {
                if (value != null && value.IsPassive) throw new ArgumentException("Passive in active slot.");
                active = value;
                ActiveSkill = value?.CopyInput() ?? default;
            }
        }
        public string ActiveName;
        public readonly List<WaveSetup> Waves = new List<WaveSetup>();
        public int MaxEnemies;
    }

    public sealed class FighterSetup
    {
        public IReadOnlyList<PassiveSpec> Passives { get; private set; } = Array.Empty<PassiveSpec>();

        public void SetPassives(params PassiveSpec[] bindings)
        {
            if (bindings == null || Array.IndexOf(bindings, null) >= 0)
                throw new ArgumentException("Missing passive binding.", nameof(bindings));
            var copy = (PassiveSpec[])bindings.Clone();
            Array.Sort(copy, (a, b) => a.Id.CompareTo(b.Id));
            for (int i = 1; i < copy.Length; i++)
                if (copy[i - 1].Id == copy[i].Id) throw new ArgumentException($"Duplicate passive {copy[i].Id}.");
            Passives = Array.AsReadOnly(copy);
        }

        internal void BindPassives(BattleWorld world, BattleActor actor)
        {
            for (int i = 0; i < Passives.Count; i++)
                if (!world.BindPassive(actor, Passives[i])) throw new InvalidOperationException($"Passive {Passives[i].Id} failed to bind.");
        }

        public ActorStats Stats;
        public SkillDefinition Attack;
        private SkillSpec primary;
        public SkillSpec AttackSpec
        {
            get => SkillSpec.Resolve(Attack, ref primary);
            set
            {
                if (value == null || value.IsPassive) throw new ArgumentException("Invalid primary skill.");
                primary = value;
                Attack = value.CopyInput();
            }
        }
        public int Speed, Radius;
        public string Prefab;
        public float Scale;
    }

    public sealed class WaveSetup
    {
        public FighterSetup Enemy;
        public int Count, GapTicks, SpawnX, MinY, MaxY;
    }
}
