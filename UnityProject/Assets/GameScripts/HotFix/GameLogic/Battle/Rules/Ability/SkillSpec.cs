using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public enum SkillDelivery { Instant, Projectile }
    public enum HitShape { Single, Circle, Line }

    // Immutable once compiled. Timing, targeting and delivery are shared by all hits.
    public sealed class SkillSpec
    {
        private readonly SkillDefinition definition;
        private readonly EffectSpec[] effects;
        private readonly int[] sourceIndices;

        public int Id => definition.Id;
        public int HitDelayTicks => definition.HitDelayTicks;
        public int CooldownTicks => definition.CooldownTicks;
        public int Range => definition.Range;
        public int AreaRadius => definition.AreaRadius;
        public int LineWidth => definition.LineWidth;
        public int ProjectileSpeed => definition.ProjectileSpeed;
        public int ProjectileRadius => definition.ProjectileRadius;
        public int Pierce => definition.Pierce;
        public int FalloffPercent => definition.FalloffPercent;
        public int MinimumPercent => definition.MinimumPercent;
        public int Repeats => definition.Repeats;
        public int RepeatDelay => definition.RepeatDelay;
        public SkillDelivery Delivery { get; }
        public HitShape Shape { get; }
        public bool Friendly { get; }
        public bool IsPassive => definition.HitDelayTicks == 0;
        public int EffectCount => effects.Length;
        public ref readonly EffectSpec this[int index] => ref effects[index];
        internal bool NeedsCure { get; }
        internal bool HasStatusRules { get; }
        internal bool NeedsHistory => sourceIndices != null;
        internal int SourceIndex(int index) => sourceIndices[index];
        public bool Legacy { get; }
        private readonly int statusCount;

        private SkillSpec(SkillDefinition skill, bool friendly, EffectSpec[] ordered, bool legacy)
        {
            statusCount = skill.Statuses?.Length ?? 0;
            skill.Statuses = null;
            definition = skill;
            effects = ordered;
            Friendly = friendly;
            Legacy = legacy;
            Delivery = skill.ProjectileSpeed > 0 ? SkillDelivery.Projectile : SkillDelivery.Instant;
            // Preserve legacy precedence: lines apply to instant casts, projectiles can splash.
            if (Delivery == SkillDelivery.Instant && skill.LineWidth > 0) Shape = HitShape.Line;
            else Shape = skill.AreaRadius > 0 ? HitShape.Circle : HitShape.Single;
            int lastDamage = -1;
            for (int i = 0; i < ordered.Length; i++)
            {
                ref readonly var effect = ref ordered[i];
                if (effect.Type == EffectType.Dispel || effect.Buff.HasExtendedRules) HasStatusRules = true;
                if (effect.Sequence <= 0 || (i > 0 && ordered[i - 1].Sequence == effect.Sequence))
                    throw new ArgumentException($"Skill {Id}: invalid or duplicate effect sequence {effect.Sequence}.");
                if (effect.Type == EffectType.Damage)
                {
                    if (friendly) throw new ArgumentException($"Skill {Id}: damage requires an enemy target.");
                    lastDamage = i;
                }
                if (effect.Type == EffectType.Heal || effect.Type == EffectType.Shield)
                {
                    if (effect.Recipient == EffectRecipient.Hit && !friendly)
                        throw new ArgumentException($"Skill {Id}: healing or shielding the hit unit requires an ally.");
                }
                if (effect.Type == EffectType.Heal || effect.Type == EffectType.LifeSteal) NeedsCure = true;
                if (effect.Type != EffectType.LifeSteal) continue;
                int source = lastDamage;
                while (source >= 0 && ordered[source].Sequence != effect.FromSequence) source--;
                if (source < 0 || ordered[source].Type != EffectType.Damage)
                    throw new ArgumentException($"Skill {Id}: effect {effect.Sequence} needs an earlier damage row.");
                // The usual damage + leech chain uses just a local scalar.
                if (source == lastDamage) continue;
                if (sourceIndices == null)
                {
                    sourceIndices = new int[ordered.Length];
                    Array.Fill(sourceIndices, -1);
                }
                sourceIndices[i] = source;
            }
        }

        // Setup fields can be adjusted before a match by simulators. Preserve the
        // compiled rows when only delivery changes, and never expose a status array.
        internal SkillDefinition CopyInput()
        {
            var input = definition;
            if (statusCount == 0) return input;
            input.Statuses = new BuffDefinition[statusCount];
            for (int i = 0; i < statusCount; i++)
                input.Statuses[i] = effects[effects.Length - statusCount + i].Buff;
            return input;
        }

        internal static SkillSpec Resolve(in SkillDefinition input, ref SkillSpec cached)
        {
            if (cached != null && cached.Matches(input)) return cached;
            if (cached != null && !cached.Legacy && cached.Id == input.Id)
                return cached = Compose(input, cached.Friendly, cached.effects);
            return cached = FromLegacy(input);
        }

        // Same ID can appear with different delivery or balance in legacy callers.
        // Compare by value, including the frozen status tail, without boxing per spawn.
        internal bool Matches(in SkillDefinition other)
        {
            if (Id != other.Id || HitDelayTicks != other.HitDelayTicks || CooldownTicks != other.CooldownTicks ||
                Range != other.Range || AreaRadius != other.AreaRadius || LineWidth != other.LineWidth ||
                ProjectileSpeed != other.ProjectileSpeed || ProjectileRadius != other.ProjectileRadius ||
                Pierce != other.Pierce || FalloffPercent != other.FalloffPercent || MinimumPercent != other.MinimumPercent ||
                Repeats != other.Repeats || RepeatDelay != other.RepeatDelay ||
                definition.FixedDamage != other.FixedDamage || definition.AttackScalePercent != other.AttackScalePercent ||
                definition.LifeStealPercent != other.LifeStealPercent || definition.DisableCrit != other.DisableCrit ||
                definition.AttackBonus != other.AttackBonus || definition.BuffTicks != other.BuffTicks ||
                definition.Heal != other.Heal || definition.Shield != other.Shield ||
                statusCount != (other.Statuses?.Length ?? 0)) return false;
            for (int i = 0; i < statusCount; i++)
            {
                var a = effects[effects.Length - statusCount + i].Buff;
                var b = other.Statuses[i];
                if (a.Id != b.Id || a.Duration != b.Duration || a.Control != b.Control ||
                    a.AttackPercent != b.AttackPercent || a.SpeedPercent != b.SpeedPercent ||
                    a.DamagePercent != b.DamagePercent || a.Interval != b.Interval ||
                    a.PeriodicDamage != b.PeriodicDamage || a.Delay != b.Delay ||
                    a.StackPolicy != b.StackPolicy || a.MaxStacks != b.MaxStacks || a.SourceScope != b.SourceScope ||
                    a.Tags != b.Tags || a.ImmuneTags != b.ImmuneTags || a.DispelType != b.DispelType) return false;
            }
            return true;
        }

        public static SkillSpec Passive(int id, PassiveAim aim, params EffectSpec[] rows)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            if (aim != PassiveAim.Self && aim != PassiveAim.EventSource)
                throw new ArgumentOutOfRangeException(nameof(aim));
            return new SkillSpec(new SkillDefinition { Id = id }, aim == PassiveAim.Self, Order(rows), false);
        }

        private static EffectSpec[] Order(EffectSpec[] rows)
        {
            if (rows == null || rows.Length == 0) throw new ArgumentException("A skill needs at least one effect.");
            var ordered = (EffectSpec[])rows.Clone();
            Array.Sort(ordered, (a, b) => a.Sequence.CompareTo(b.Sequence));
            return ordered;
        }

        public static SkillSpec Compose(SkillDefinition delivery, bool friendly, params EffectSpec[] rows)
        {
            TimedSkillComponent.Validate(delivery);
            if (delivery.FixedDamage != 0 || delivery.AttackScalePercent != 0 || delivery.LifeStealPercent != 0 ||
                delivery.Heal != 0 || delivery.Shield != 0 || delivery.DisableCrit || delivery.BuffTicks != 0 ||
                delivery.Statuses?.Length > 0)
                throw new ArgumentException("Explicit effects cannot be mixed with legacy effect fields.");
            if (friendly && (delivery.AreaRadius > 0 || delivery.LineWidth > 0 || delivery.ProjectileSpeed > 0))
                throw new ArgumentException("Allied effects require an explicit unit target.");
            return new SkillSpec(delivery, friendly, Order(rows), false);
        }

        public static SkillSpec FromLegacy(SkillDefinition skill)
        {
            TimedSkillComponent.Validate(skill);
            bool friendly = skill.Heal > 0 || skill.Shield > 0;
            var effects = new List<EffectSpec>(3);
            if (friendly)
            {
                if (skill.Heal > 0) effects.Add(EffectSpec.Heal(10, skill.Heal));
                if (skill.Shield > 0) effects.Add(EffectSpec.Shield(20, skill.Shield));
            }
            else
            {
                effects.Add(EffectSpec.LegacyDamage(10, skill));
                if (skill.LifeStealPercent > 0)
                    effects.Add(EffectSpec.LifeSteal(20, 10, skill.LifeStealPercent * 100));
            }
            int sequence = effects[effects.Count - 1].Sequence + 10;
            if (skill.BuffTicks > 0)
            {
                var bonus = new BuffDefinition { Id = skill.Id, Duration = skill.BuffTicks };
                effects.Add(EffectSpec.ApplyBuff(sequence, bonus, EffectRecipient.Caster, skill.AttackBonus));
                sequence += 10;
            }
            if (skill.Statuses != null)
            {
                foreach (var buff in skill.Statuses)
                {
                    effects.Add(EffectSpec.ApplyBuff(sequence, buff));
                    sequence += 10;
                }
            }
            return new SkillSpec(skill, friendly, effects.ToArray(), true);
        }
    }
}
