using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public sealed class StatusChanged
    {
        public int Id;
        public bool Removed;
        public long SourceId;
        public long InstanceId;
        public int Stacks;
    }

    public sealed class CombatStatuses : Component
    {
        private sealed class Status
        {
            public BuffDefinition Data;
            public long SourceId, InstanceId, Start, End, NextPulse;
            public FloatModifier Attack, Speed, Damage;
            public int Flat;
            public int Stacks = 1;
            public bool Active = true;
            public PassiveChain Origin;

            public bool EarlierThan(Status other)
            {
                if (Start != other.Start) return Start < other.Start;
                if (Data.Id != other.Data.Id) return Data.Id < other.Data.Id;
                if (SourceId != other.SourceId) return SourceId < other.SourceId;
                return InstanceId < other.InstanceId;
            }
        }

        private readonly List<Status> entries = new List<Status>();
        private BattleActor owner;
        private long lastInstance;
        private bool updating;
        public int Count { get; private set; }
        public BuffTag ImmuneTags { get; private set; }

        public override void Awake() => owner = GetEntity<BattleActor>();

        public bool Contains(int id) => Stacks(id) != 0;

        public int Stacks(int id, long sourceId = 0)
        {
            int total = 0;
            foreach (var item in entries)
                if (item.Active && item.Data.Id == id && (sourceId == 0 || sourceId == item.SourceId))
                    total += item.Stacks;
            return total;
        }

        private Status Find(in BuffDefinition data, long sourceId)
        {
            foreach (var entry in entries)
            {
                if (!entry.Active || entry.Data.Id != data.Id || entry.Data.SourceScope != data.SourceScope) continue;
                if (data.SourceScope == BuffSourceScope.Shared || entry.SourceId == sourceId) return entry;
            }
            return null;
        }

        internal void Apply(BattleActor source, BuffDefinition data, int flat = 0, PassiveChain origin = null)
        {
            if (IsDisposed || !owner.Alive || !source.Alive || (ImmuneTags & data.Tags) != 0) return;
            if (data.MaxStacks == 0) data.MaxStacks = 1;
            long now = owner.Battle.TickNumber;
            var entry = Find(data, source.Id);
            if (entry != null)
            {
                if (data.StackPolicy != BuffStackPolicy.Replace && SameModifiers(entry, data, flat))
                {
                    if (entry.Data.Interval != data.Interval ||
                        (entry.Data.PeriodicDamage == 0 && data.PeriodicDamage > 0))
                        entry.NextPulse = now + data.Interval;
                    entry.Data = data;
                    entry.SourceId = source.Id;
                    entry.Origin = origin;
                    entry.End = now + data.Duration;
                    if (data.StackPolicy == BuffStackPolicy.Stack && entry.Stacks < data.MaxStacks)
                    {
                        entry.Stacks++;
                        ApplyModifiers(entry);
                        if (entry.Active && owner.Alive) Notify(entry, false);
                    }
                    return;
                }
                Remove(entry, true);
                // A removal listener can install a newer instance, grant immunity or kill either actor.
                if (IsDisposed || !owner.Alive || !source.Alive || (ImmuneTags & data.Tags) != 0 ||
                    Find(data, source.Id) != null) return;
            }
            var status = new Status
            {
                Data = data, SourceId = source.Id, Flat = flat, Origin = origin,
                InstanceId = ++lastInstance, Start = now, End = now + data.Duration, NextPulse = now + data.Interval
            };
            entries.Add(status);
            Count++;
            owner.ControlMask |= data.Control;
            ImmuneTags |= data.ImmuneTags;
            ApplyModifiers(status);
            if (status.Active && owner.Alive) Notify(status, false);
        }

        private static bool SameModifiers(Status entry, in BuffDefinition data, int flat)
        {
            var old = entry.Data;
            return entry.Flat == flat && old.AttackPercent == data.AttackPercent &&
                old.SpeedPercent == data.SpeedPercent && old.DamagePercent == data.DamagePercent &&
                old.Control == data.Control && old.ImmuneTags == data.ImmuneTags &&
                old.StackPolicy == data.StackPolicy && old.MaxStacks == data.MaxStacks;
        }

        private void ApplyModifiers(Status status)
        {
            var stats = owner.Attributes;
            var data = status.Data;
            bool flat = status.Flat != 0;
            Set(stats.Attack, ref status.Attack, flat ? ModifierType.Add : ModifierType.FinalPctAdd,
                flat ? status.Flat : data.AttackPercent, status.Stacks);
            if (!status.Active || !owner.Alive) return;
            Set(stats.MoveSpeed, ref status.Speed, ModifierType.FinalPctAdd, data.SpeedPercent, status.Stacks);
            if (!status.Active || !owner.Alive) return;
            Set(stats.CauseDamage, ref status.Damage, ModifierType.FinalPctAdd, data.DamagePercent, status.Stacks);
        }

        private static void Set(FloatNumeric numeric, ref FloatModifier handle, ModifierType type, int value, int stacks)
        {
            if (value == 0) return;
            float total = (float)((long)value * stacks);
            if (handle != null)
            {
                numeric.SetModifierValue(type, handle, total);
                return;
            }
            // AddModifier publishes synchronously. Cleanup must already know the handle.
            handle = new FloatModifier { Value = total };
            numeric.AddModifier(type, handle);
        }

        private void Notify(Status status, bool removed)
        {
            int id = status.Data.Id;
            owner.Views?.Record(owner, status: removed ? -id : id);
            owner.Publish(new StatusChanged
            {
                Id = id, SourceId = status.SourceId, InstanceId = status.InstanceId,
                Stacks = removed ? 0 : status.Stacks, Removed = removed
            });
        }

        public int Dispel(DispelType type, int count = 0)
        {
            if (type != DispelType.Buff && type != DispelType.Debuff) throw new ArgumentOutOfRangeException(nameof(type));
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            long cutoff = lastInstance;
            int removed = 0;
            while (!IsDisposed && owner.Alive && (count == 0 || removed < count))
            {
                Status first = null;
                foreach (var entry in entries)
                {
                    if (!entry.Active || entry.InstanceId > cutoff || entry.Data.DispelType != type) continue;
                    if (first == null || entry.EarlierThan(first)) first = entry;
                }
                if (first == null) break;
                Remove(first, true);
                removed++;
            }
            return removed;
        }

        private void Remove(Status status, bool notify)
        {
            if (!status.Active) return;
            status.Active = false;
            Count--;
            if (!updating) entries.Remove(status);
            owner.ControlMask = 0;
            ImmuneTags = BuffTag.None;
            foreach (var item in entries)
            {
                if (!item.Active) continue;
                owner.ControlMask |= item.Data.Control;
                ImmuneTags |= item.Data.ImmuneTags;
            }
            var stats = owner.Attributes;
            if (status.Attack != null && !stats.Attack.IsDisposed)
                stats.Attack.RemoveModifier(status.Flat != 0 ? ModifierType.Add : ModifierType.FinalPctAdd, status.Attack);
            if (status.Speed != null && !stats.MoveSpeed.IsDisposed)
                stats.MoveSpeed.RemoveModifier(ModifierType.FinalPctAdd, status.Speed);
            if (status.Damage != null && !stats.CauseDamage.IsDisposed)
                stats.CauseDamage.RemoveModifier(ModifierType.FinalPctAdd, status.Damage);
            if (notify && !IsDisposed && owner.Alive) Notify(status, true);
        }

        public override void Update()
        {
            if (Count == 0 || updating || !owner.Alive) return;
            long now = owner.Battle.TickNumber;
            updating = true;
            try
            {
                // Defer compaction until all original slots have been visited once.
                for (int i = entries.Count - 1; i >= 0 && !IsDisposed && owner.Alive; i--)
                {
                    var status = entries[i];
                    if (!status.Active) continue;
                    if (status.Data.PeriodicDamage > 0 && now >= status.NextPulse && now <= status.End)
                    {
                        status.NextPulse += status.Data.Interval;
                        if (owner.Battle.TryGetActor(status.SourceId, out var source) && source.Alive &&
                            source.TryGet(out TimedSkillComponent slot))
                        {
                            long amount = (long)status.Data.PeriodicDamage * status.Stacks;
                            slot.ResolveDamage(owner, DamageSource.Buff, (int)Math.Min(int.MaxValue, amount), false, 100,
                                status.Origin);
                        }
                    }
                    if (status.Active && now >= status.End && owner.Alive) Remove(status, true);
                }
            }
            finally
            {
                updating = false;
                if (Count != entries.Count) entries.RemoveAll(status => !status.Active);
            }
        }

        internal void InspectState(System.Action<long, string, long> write)
        {
            foreach (var entry in entries)
            {
                if (!entry.Active) continue;
                write(owner.Id, $"BuffSource[{entry.Data.Id}]", entry.SourceId);
                write(owner.Id, $"BuffEnd[{entry.Data.Id}]", entry.End);
                write(owner.Id, $"BuffPulse[{entry.Data.Id}]", entry.NextPulse);
                if (entry.Origin != null) write(owner.Id, $"BuffRoot[{entry.Data.Id}]", entry.Origin.Id);
                if (!entry.Data.HasExtendedRules) continue;
                write(owner.Id, $"BuffInstance[{entry.Data.Id}]", entry.InstanceId);
                write(owner.Id, $"BuffStart[{entry.Data.Id}]", entry.Start);
                write(owner.Id, $"BuffStacks[{entry.Data.Id}]", entry.Stacks);
            }
        }

        public override void OnDestroy()
        {
            updating = true;
            for (int i = entries.Count - 1; i >= 0; i--) Remove(entries[i], false);
            entries.Clear();
            updating = false;
        }
    }
}
