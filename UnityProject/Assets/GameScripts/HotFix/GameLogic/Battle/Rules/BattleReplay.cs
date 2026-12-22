using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public enum BattleCommandType { Move, Stop, Cast, SelectTarget, ClearInput }

    [Serializable]
    public struct BattleCommand
    {
        public long ExecuteTick, Sequence, ActorId, TargetId;
        public BattleCommandType Type;
        public int X, Y, SkillId;
    }

    // Field-only DTO so both Unity JsonUtility and the headless runner can persist a recording.
    [Serializable]
    public sealed class BattleReplay
    {
        public const int CurrentRules = 4;
        public int RulesVersion, StageId, Seed, TickRate, MaxTicks;
        public string ConfigId;
        public BattleCommand[] Commands;

        internal void Validate(BattleSetup setup, long playerId, string currentConfig, int expectedRules)
        {
            if (RulesVersion != expectedRules || StageId != setup.StageId || TickRate != setup.TickRate ||
                MaxTicks <= 0 || Commands == null || ConfigId != currentConfig)
                throw new ArgumentException("Recording rules or battle configuration do not match.");
            long previousTick = 0, previousSequence = 0;
            foreach (var command in Commands)
            {
                if (command.ActorId != playerId || command.ExecuteTick < 1 || command.ExecuteTick > MaxTicks ||
                    command.ExecuteTick < previousTick || command.Sequence <= previousSequence ||
                    (uint)command.Type > (uint)BattleCommandType.ClearInput ||
                    command.X < -100 || command.X > 100 || command.Y < -100 || command.Y > 100 ||
                    command.TargetId < 0 ||
                    (command.Type == BattleCommandType.Cast && command.SkillId != setup.ActiveSkill.Id))
                    throw new ArgumentException($"Invalid recorded command {command.Sequence} at tick {command.ExecuteTick}.");
                previousTick = command.ExecuteTick;
                previousSequence = command.Sequence;
            }
        }

        // Reconstruct the old wire fields only for rows whose behavior is lossless.
        // Zero flat damage, extra hits and ordered delayed buffs require the new format.
        private static bool TryVersionOne(SkillSpec spec, out SkillDefinition input)
        {
            input = spec.CopyInput();
            if (spec.Legacy) return true;
            ref readonly var hit = ref spec[0];
            if (hit.Type != EffectType.Damage || spec.Friendly) return false;
            if (hit.Basis == ValueBasis.Flat && hit.Value > 0) input.FixedDamage = hit.Value;
            else if (hit.Basis != ValueBasis.BasicAttack) return false;
            input.DisableCrit = !hit.CanCrit;
            int index = 1;
            if (index < spec.EffectCount && spec[index].Type == EffectType.LifeSteal)
            {
                long ratio = spec[index++].RatioBp;
                if (ratio == 0 || ratio % 100 != 0) return false;
                input.LifeStealPercent = (int)(ratio / 100);
            }
            if (index < spec.EffectCount && spec[index].Recipient == EffectRecipient.Caster)
            {
                ref readonly var bonus = ref spec[index++];
                var data = bonus.Buff;
                if (bonus.Type != EffectType.ApplyBuff || bonus.Value <= 0 || data.Id != spec.Id ||
                    data.Control != 0 || data.AttackPercent != 0 || data.SpeedPercent != 0 ||
                    data.DamagePercent != 0 || data.Delay != 0 || data.Interval != 0 || data.PeriodicDamage != 0)
                    return false;
                input.AttackBonus = bonus.Value;
                input.BuffTicks = data.Duration;
            }
            if (index == spec.EffectCount) return true;
            input.Statuses = new BuffDefinition[spec.EffectCount - index];
            for (int i = 0; index < spec.EffectCount; i++, index++)
            {
                ref readonly var row = ref spec[index];
                if (row.Type != EffectType.ApplyBuff || row.Recipient != EffectRecipient.Hit ||
                    row.Value != 0 || row.Buff.Delay != 0) return false;
                input.Statuses[i] = row.Buff;
            }
            return true;
        }

        // Only gameplay data participates. Art, translations and runtime frame rate may differ.
        internal static string Fingerprint(BattleSetup setup, out int rulesVersion)
        {
            ulong value = 14695981039346656037UL;
            int version = 1;
            void Mix(int number) => value = unchecked((value ^ (uint)number) * 1099511628211UL);
            void Buff(BuffDefinition buff)
            {
                Mix(buff.Id); Mix(buff.Duration); Mix(buff.Control); Mix(buff.AttackPercent);
                Mix(buff.SpeedPercent); Mix(buff.DamagePercent); Mix(buff.Delay);
                Mix(buff.Interval); Mix(buff.PeriodicDamage);
            }
            void Skill(SkillSpec spec)
            {
                SkillDefinition skill = default;
                if (spec != null && (spec.IsPassive || spec.HasStatusRules || !TryVersionOne(spec, out skill)))
                {
                    version = Math.Max(version, spec.HasStatusRules ? 3 : 2);
                    Mix(-1); Mix(spec.Friendly ? 1 : 0); Mix(spec.EffectCount);
                    if (spec.HasStatusRules) Mix(spec.Legacy ? 1 : 0);
                    for (int i = 0; i < spec.EffectCount; i++)
                    {
                        ref readonly var effect = ref spec[i];
                        Mix(effect.Sequence); Mix((int)effect.Type); Mix((int)effect.Recipient);
                        Mix((int)effect.Basis); Mix(effect.Value); Mix((int)effect.RatioBp);
                        Mix(effect.CanCrit ? 1 : 0); Mix(effect.FromSequence); Buff(effect.Buff);
                        if (!spec.HasStatusRules) continue;
                        var data = effect.Buff;
                        Mix((int)effect.DispelType); Mix((int)data.StackPolicy); Mix(Math.Max(1, data.MaxStacks));
                        Mix((int)data.SourceScope); Mix((int)data.Tags); Mix((int)data.ImmuneTags);
                        Mix((int)data.DispelType);
                    }
                    skill = spec.CopyInput();
                }
                MixInput(skill);
            }
            void MixInput(SkillDefinition skill)
            {
                Mix(skill.Id); Mix(skill.HitDelayTicks); Mix(skill.CooldownTicks); Mix(skill.FixedDamage);
                Mix(skill.AttackScalePercent); Mix(skill.Range); Mix(skill.AreaRadius); Mix(skill.LifeStealPercent);
                Mix(skill.DisableCrit ? 1 : 0); Mix(skill.AttackBonus); Mix(skill.BuffTicks);
                Mix(skill.Heal); Mix(skill.Shield); Mix(skill.ProjectileSpeed); Mix(skill.ProjectileRadius);
                Mix(skill.Pierce); Mix(skill.FalloffPercent); Mix(skill.MinimumPercent);
                Mix(skill.LineWidth); Mix(skill.Repeats); Mix(skill.RepeatDelay);
                Mix(skill.Statuses?.Length ?? 0);
                if (skill.Statuses == null) return;
                foreach (var buff in skill.Statuses) Buff(buff);
            }
            void Unit(FighterSetup unit)
            {
                Mix(unit.Stats.MaxHealth); Mix(unit.Stats.Attack); Mix(unit.Stats.Defense);
                Mix(BitConverter.SingleToInt32Bits(unit.Stats.CriticalProbability));
                Mix(unit.Speed); Mix(unit.Radius);
                Skill(unit.AttackSpec);
                if (unit.Passives.Count == 0) return;
                version = CurrentRules;
                Mix(-2); Mix(unit.Passives.Count);
                foreach (var binding in unit.Passives)
                {
                    Mix(binding.Id); Mix((int)binding.Event); Mix((int)binding.Condition);
                    Mix(binding.ThresholdBp); Mix(binding.ChanceBp); Mix(binding.CooldownTicks);
                    Mix(binding.Priority); Mix(binding.AllowTriggered ? 1 : 0);
                    Skill(binding.Skill);
                }
            }
            Mix(setup.StageId); Mix(setup.TickRate); Mix(setup.MaxTicks);
            Mix(setup.HalfWidth); Mix(setup.HalfHeight); Mix(setup.Start.X); Mix(setup.Start.Y);
            Unit(setup.Hero);
            Skill(setup.ActiveSpec);
            foreach (var wave in setup.Waves)
            {
                Mix(wave.Count); Mix(wave.GapTicks); Mix(wave.SpawnX); Mix(wave.MinY); Mix(wave.MaxY);
                Unit(wave.Enemy);
            }
            rulesVersion = version;
            return value.ToString("X16");
        }
    }

    internal sealed class BattleInputs
    {
        private readonly List<BattleCommand> commands;
        private readonly long playerId;
        private long sequence;
        private int cursor;
        public bool Replaying { get; }
        public bool CastQueued { get; private set; }

        public BattleInputs(long playerId, BattleReplay playback)
        {
            this.playerId = playerId;
            Replaying = playback != null;
            commands = Replaying ? new List<BattleCommand>(playback.Commands) : new List<BattleCommand>();
        }

        public void Enqueue(long tick, BattleCommandType type, BattlePoint direction = default,
            int skill = 0, long target = 0)
        {
            if (Replaying) throw new InvalidOperationException("Playback does not accept live input.");
            if (type == BattleCommandType.ClearInput)
            {
                commands.RemoveRange(cursor, commands.Count - cursor);
                CastQueued = false;
            }
            if (type == BattleCommandType.Move || type == BattleCommandType.Stop)
            {
                // Only the final stick sample matters within one input tick.
                for (int i = commands.Count - 1; i >= cursor; --i)
                {
                    if (commands[i].Type != BattleCommandType.Move && commands[i].Type != BattleCommandType.Stop) continue;
                    commands.RemoveAt(i);
                    break;
                }
            }
            if (type == BattleCommandType.Cast) CastQueued = true;
            commands.Add(new BattleCommand
            {
                ExecuteTick = tick, Sequence = ++sequence, ActorId = playerId, Type = type,
                X = direction.X, Y = direction.Y, SkillId = skill, TargetId = target
            });
        }

        public bool TryRead(long tick, out BattleCommand command)
        {
            if (cursor >= commands.Count || commands[cursor].ExecuteTick > tick)
            {
                command = default;
                return false;
            }
            command = commands[cursor++];
            if (command.Type == BattleCommandType.Cast) CastQueued = false;
            return true;
        }

        public BattleCommand[] Capture()
        {
            var result = new BattleCommand[cursor];
            commands.CopyTo(0, result, 0, cursor);
            return result;
        }
    }
}
