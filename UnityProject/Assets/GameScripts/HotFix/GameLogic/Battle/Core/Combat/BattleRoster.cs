using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // Keep the readiness scan and dense slot maintenance in the compiled runtime.
    public sealed class BattleRoster
    {
        private readonly struct Entry
        {
            public readonly BattleActor Actor;
            public readonly SkillClock Skill;
            public readonly long Delay;

            public Entry(BattleActor actor, SkillClock skill, long delay)
            {
                Actor = actor;
                Skill = skill;
                Delay = delay;
            }
        }

        private readonly List<Entry> units = new List<Entry>();
        private readonly Dictionary<long, int> slots = new Dictionary<long, int>();
        public int Count => units.Count;
        public BattleActor this[int index] => units[index].Actor;

        public void Add(BattleActor actor, SkillClock skill, long delay)
        {
            slots.Add(actor.Id, units.Count);
            units.Add(new Entry(actor, skill, delay));
        }

        public bool Remove(BattleActor actor)
        {
            if (!slots.TryGetValue(actor.Id, out var index)) return false;
            int last = units.Count - 1;
            units[index] = units[last];
            slots[units[index].Actor.Id] = index;
            units.RemoveAt(last);
            slots.Remove(actor.Id);
            return true;
        }

        public void CollectReady(long tick, List<BattleActor> ready)
        {
            ready.Clear();
            for (int i = 0; i < units.Count; i++)
            {
                var unit = units[i];
                if (tick > unit.Delay && unit.Skill.CooldownRemainingTicks == 0 &&
                    unit.Skill.Enable && !unit.Skill.IsDisposed)
                    ready.Add(unit.Actor);
            }
        }

        public void Clear()
        {
            units.Clear();
            slots.Clear();
        }
    }
}
