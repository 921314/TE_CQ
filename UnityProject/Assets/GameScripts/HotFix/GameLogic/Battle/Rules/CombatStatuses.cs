using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public sealed class StatusChanged
    {
        public int Id;
        public bool Removed;
    }

    // One instance per status id. Reapplication refreshes duration and updates the source.
    public sealed class CombatStatuses : Component
    {
        private sealed class Status
        {
            public BuffDefinition Data;
            public long SourceId;
            public long End, NextPulse;
            public FloatModifier Attack, Speed, Damage;
            public int Flat;
        }

        private readonly List<Status> entries = new List<Status>();
        private BattleActor owner;
        public int Count => entries.Count;

        public override void Awake() => owner = GetEntity<BattleActor>();

        public bool Contains(int id)
        {
            foreach (var item in entries) if (item.Data.Id == id) return true;
            return false;
        }

        internal void Apply(BattleActor source, BuffDefinition data, int flat = 0)
        {
            if (!owner.Alive) return;
            long now = owner.Battle.TickNumber;
            for (int index = 0; index < entries.Count; index++)
            {
                var entry = entries[index];
                if (entry.Data.Id != data.Id) continue;
                if (entry.Flat == flat && entry.Data.AttackPercent == data.AttackPercent &&
                    entry.Data.DamagePercent == data.DamagePercent && entry.Data.SpeedPercent == data.SpeedPercent &&
                    entry.Data.Control == data.Control)
                {
                    if (entry.Data.Interval != data.Interval) entry.NextPulse = now + data.Interval;
                    entry.Data = data;
                    entry.SourceId = source.Id;
                    entry.End = now + data.Duration;
                    return;
                }
                Remove(entry, true);
                break;
            }
            var status = new Status
            {
                Data = data, SourceId = source.Id, Flat = flat,
                End = now + data.Duration, NextPulse = now + data.Interval
            };
            entries.Add(status);
            var stats = owner.Attributes;
            status.Attack = Modify(stats.Attack, flat != 0 ? flat : data.AttackPercent, flat != 0);
            status.Speed = Modify(stats.MoveSpeed, data.SpeedPercent, false);
            status.Damage = Modify(stats.CauseDamage, data.DamagePercent, false);
            owner.ControlMask |= data.Control;
            Notify(data.Id, false);
        }

        private static FloatModifier Modify(FloatNumeric numeric, int value, bool flat)
        {
            if (value == 0) return null;
            var modifier = new FloatModifier { Value = value };
            numeric.AddModifier(flat ? ModifierType.Add : ModifierType.FinalPctAdd, modifier);
            return modifier;
        }

        private void Notify(int id, bool removed)
        {
            owner.Views?.Record(owner, status: removed ? -id : id);
            owner.Publish(new StatusChanged { Id = id, Removed = removed });
        }

        private void Remove(Status status, bool notify)
        {
            if (!entries.Remove(status)) return;
            var stats = owner.Attributes;
            if (status.Attack != null)
                stats.Attack.RemoveModifier(status.Flat != 0 ? ModifierType.Add : ModifierType.FinalPctAdd, status.Attack);
            if (status.Speed != null) stats.MoveSpeed.RemoveModifier(ModifierType.FinalPctAdd, status.Speed);
            if (status.Damage != null) stats.CauseDamage.RemoveModifier(ModifierType.FinalPctAdd, status.Damage);
            owner.ControlMask = 0;
            foreach (var item in entries) owner.ControlMask |= item.Data.Control;
            if (notify) Notify(status.Data.Id, true);
        }

        public override void Update()
        {
            if (!owner.Alive) return;
            long now = owner.Battle.TickNumber;
            for (int i = entries.Count - 1; i >= 0 && owner.Alive; i--)
            {
                if (i >= entries.Count) continue;
                var status = entries[i];
                if (status.Data.PeriodicDamage > 0 && now >= status.NextPulse && now <= status.End)
                {
                    status.NextPulse += status.Data.Interval;
                    if (owner.Battle.TryGetActor(status.SourceId, out var source) && source.Alive &&
                        source.TryGet(out TimedSkillComponent slot))
                        slot.Damage(owner, new SkillDefinition { FixedDamage = status.Data.PeriodicDamage }, 100, true);
                }
                if (now >= status.End && owner.Alive) Remove(status, true);
            }
        }

        public override void OnDestroy()
        {
            if (!owner.Attributes.Attack.IsDisposed)
                while (entries.Count > 0) Remove(entries[entries.Count - 1], false);
            entries.Clear();
        }
    }
}
