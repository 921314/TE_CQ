using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // A value snapshot. Damage and healing accumulate until the next presentation frame.
    public struct BattleViewChange
    {
        public long Tick;
        public long LastHitTick;
        public long ActorId;
        public long LastTargetId;
        public int LastSkillId;
        public int Health;
        public int MaxHealth;
        public int Shield;
        public int StatusId;
        public BattlePoint Position;
        public long Damage;
        public long Healing;
        public bool Critical;
        public bool Died;
    }

    public sealed class BattleViewBuffer
    {
        private readonly List<BattleViewChange> changes = new List<BattleViewChange>();
        private readonly Dictionary<long, int> slots = new Dictionary<long, int>();
        internal long Tick { get; set; }
        public int Count => changes.Count;
        public BattleViewChange this[int index] => changes[index];

        public void Record(BattleActor actor, int damage = 0, int healing = 0,
            bool critical = false, bool died = false, int skill = 0, long target = 0, int status = 0)
        {
            if (!slots.TryGetValue(actor.Id, out int slot))
            {
                slot = changes.Count;
                slots.Add(actor.Id, slot);
                changes.Add(new BattleViewChange { ActorId = actor.Id, LastHitTick = -1 });
            }
            var change = changes[slot];
            change.Tick = Tick;
            if (damage > 0) change.LastHitTick = Tick;
            change.Health = actor.CurrentHealth.Value;
            change.MaxHealth = actor.CurrentHealth.MaxValue;
            change.Shield = actor.Shield;
            change.Position = actor.Point;
            change.Damage += damage;
            change.Healing += healing;
            change.Critical |= critical;
            if (status != 0) change.StatusId = status;
            change.Died |= died;
            if (skill != 0)
            {
                change.LastSkillId = skill;
                change.LastTargetId = target;
            }
            changes[slot] = change;
        }

        // Consume by index after Advance(), then clear once per rendered frame.
        public void Clear()
        {
            if (changes.Count == 0) return;
            changes.Clear();
            slots.Clear();
        }
    }
}
