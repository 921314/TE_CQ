using System;
using System.Buffers;

namespace EGamePlay.Combat
{
    internal static class EffectExecutor
    {
        // Each hit owns its own results, including nested hits triggered by passives.
        internal static void Execute(BattleWorld world, BattleActor caster, BattleActor target,
            SkillSpec skill, int percent)
        {
            if (!caster.Alive || !target.Alive || !caster.TryGet(out TimedSkillComponent slot)) return;
            int lastDamage = 0;
            int[] history = skill.NeedsHistory ? ArrayPool<int>.Shared.Rent(skill.EffectCount) : null;
            world.BeginEffects();
            try
            {
                for (int i = 0; i < skill.EffectCount && caster.Alive; i++)
                {
                    ref readonly var effect = ref skill[i];
                    var recipient = effect.Recipient == EffectRecipient.Caster ? caster : target;
                    if (effect.Type == EffectType.Damage)
                    {
                        lastDamage = target.Alive ? Damage(slot, caster, target, effect, percent, skill.Legacy) : 0;
                        if (history != null) history[i] = lastDamage;
                        continue;
                    }
                    if (!recipient.Alive) continue;
                    switch (effect.Type)
                    {
                        case EffectType.LifeSteal:
                            int source = history == null ? -1 : skill.SourceIndex(i);
                            int loss = source < 0 ? lastDamage : history[source];
                            slot.Heal(caster, (int)(loss * effect.RatioBp / 10000));
                            break;
                        case EffectType.Heal:
                            slot.Heal(recipient, effect.Value);
                            break;
                        case EffectType.Shield:
                            int amount = effect.Basis == ValueBasis.MaxHP
                                ? (int)Math.Min(int.MaxValue, recipient.CurrentHealth.MaxValue * effect.RatioBp / 10000)
                                : effect.Value;
                            recipient.Shield = Math.Max(recipient.Shield, amount);
                            world.Views?.Record(recipient);
                            break;
                        case EffectType.ApplyBuff:
                            world.ApplyOrScheduleBuff(caster, recipient, skill, effect);
                            break;
                        case EffectType.Dispel:
                            if (recipient.TryGet(out CombatStatuses statuses))
                                statuses.Dispel(effect.DispelType, effect.Value);
                            break;
                    }
                }
            }
            finally
            {
                if (history != null) ArrayPool<int>.Shared.Return(history);
                world.EndEffects();
            }
        }

        private static int Damage(TimedSkillComponent slot, BattleActor caster, BattleActor target,
            in EffectSpec effect, int percent, bool legacy)
        {
            int amount = effect.Value;
            if (effect.Basis == ValueBasis.Attack)
            {
                // Preserve the previous rounding boundary of whole-percent multipliers.
                double scale = legacy
                    ? (double)caster.Attributes.Attack.Value * (effect.RatioBp / 100) / 100.0
                    : (double)caster.Attributes.Attack.Value * effect.RatioBp / 10000.0;
                amount = DamageEvent.RoundDamage(amount + scale);
            }
            bool basic = effect.Basis == ValueBasis.BasicAttack || (legacy && amount == 0);
            return slot.ResolveDamage(target, basic ? DamageSource.Attack : DamageSource.Skill,
                amount, effect.CanCrit, percent);
        }
    }
}
