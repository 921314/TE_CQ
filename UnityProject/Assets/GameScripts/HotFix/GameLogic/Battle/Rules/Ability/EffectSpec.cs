using System;

namespace EGamePlay.Combat
{
    public enum EffectType { Damage, Heal, LifeSteal, Shield, ApplyBuff, Dispel }
    public enum EffectRecipient { Hit, Caster }
    public enum ValueBasis { None, BasicAttack, Flat, Attack, MaxHP, HealthDamage }

    // BuffDefinition is a value type. An effect never retains the source status array.
    public readonly struct EffectSpec
    {
        public readonly int Sequence;
        public readonly EffectType Type;
        public readonly EffectRecipient Recipient;
        public readonly ValueBasis Basis;
        public readonly int Value;
        public readonly long RatioBp;
        public readonly bool CanCrit;
        public readonly int FromSequence;
        public readonly BuffDefinition Buff;
        public readonly DispelType DispelType;

        private EffectSpec(int sequence, EffectType type, EffectRecipient recipient, ValueBasis basis,
            int value = 0, long ratioBp = 0, bool canCrit = false, int fromSequence = 0,
            BuffDefinition buff = default, DispelType dispelType = DispelType.None)
        {
            if (sequence <= 0) throw new ArgumentOutOfRangeException(nameof(sequence));
            if (recipient != EffectRecipient.Hit && recipient != EffectRecipient.Caster)
                throw new ArgumentOutOfRangeException(nameof(recipient));
            Sequence = sequence;
            Type = type;
            Recipient = recipient;
            Basis = basis;
            Value = value;
            RatioBp = ratioBp;
            CanCrit = canCrit;
            FromSequence = fromSequence;
            Buff = buff;
            DispelType = dispelType;
        }

        public static EffectSpec BasicAttack(int sequence, bool canCrit = true) =>
            new EffectSpec(sequence, EffectType.Damage, EffectRecipient.Hit, ValueBasis.BasicAttack, canCrit: canCrit);

        public static EffectSpec Damage(int sequence, int value, int attackRatioBp = 0, bool canCrit = false)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            if (attackRatioBp < 0) throw new ArgumentOutOfRangeException(nameof(attackRatioBp));
            return new EffectSpec(sequence, EffectType.Damage, EffectRecipient.Hit,
                attackRatioBp == 0 ? ValueBasis.Flat : ValueBasis.Attack, value, attackRatioBp, canCrit);
        }

        internal static EffectSpec LegacyDamage(int sequence, in SkillDefinition skill)
        {
            if (skill.AttackScalePercent == 0)
                return skill.FixedDamage == 0 ? BasicAttack(sequence, !skill.DisableCrit)
                    : Damage(sequence, skill.FixedDamage, canCrit: !skill.DisableCrit);
            // Legacy coefficients are signed whole percentages and may exceed int after conversion.
            return new EffectSpec(sequence, EffectType.Damage, EffectRecipient.Hit, ValueBasis.Attack,
                skill.FixedDamage, (long)skill.AttackScalePercent * 100, !skill.DisableCrit);
        }

        public static EffectSpec LifeSteal(int sequence, int fromSequence, int ratioBp)
        {
            if (ratioBp < 0 || ratioBp > 10000) throw new ArgumentOutOfRangeException(nameof(ratioBp));
            return new EffectSpec(sequence, EffectType.LifeSteal, EffectRecipient.Caster,
                ValueBasis.HealthDamage, ratioBp: ratioBp, fromSequence: fromSequence);
        }

        public static EffectSpec Heal(int sequence, int value, EffectRecipient recipient = EffectRecipient.Hit)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            return new EffectSpec(sequence, EffectType.Heal, recipient, ValueBasis.Flat, value);
        }

        public static EffectSpec Shield(int sequence, int value, EffectRecipient recipient = EffectRecipient.Hit)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            return new EffectSpec(sequence, EffectType.Shield, recipient, ValueBasis.Flat, value);
        }

        public static EffectSpec MaxHealthShield(int sequence, int ratioBp, EffectRecipient recipient = EffectRecipient.Caster)
        {
            if (ratioBp < 0) throw new ArgumentOutOfRangeException(nameof(ratioBp));
            return new EffectSpec(sequence, EffectType.Shield, recipient, ValueBasis.MaxHP, ratioBp: ratioBp);
        }

        public static EffectSpec ApplyBuff(int sequence, BuffDefinition buff,
            EffectRecipient recipient = EffectRecipient.Hit, int flatAttack = 0)
        {
            TimedSkillComponent.ValidateBuff(buff);
            if (flatAttack != 0 && buff.AttackPercent != 0)
                throw new ArgumentException("A buff cannot mix flat and percentage attack modifiers.");
            return new EffectSpec(sequence, EffectType.ApplyBuff, recipient, ValueBasis.None, flatAttack, buff: buff);
        }

        // Count is measured in whole instances. Zero removes every eligible instance.
        public static EffectSpec Dispel(int sequence, DispelType type, int count = 0,
            EffectRecipient recipient = EffectRecipient.Hit)
        {
            if (type != DispelType.Buff && type != DispelType.Debuff) throw new ArgumentOutOfRangeException(nameof(type));
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            return new EffectSpec(sequence, EffectType.Dispel, recipient, ValueBasis.None, count, dispelType: type);
        }
    }
}
