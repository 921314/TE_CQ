using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // A periodic effect may outlive the original hit. Retain IDs only, never actor references.
    internal sealed class PassiveChain
    {
        internal long Id;
        internal bool Retained, Overflow;
        internal readonly HashSet<(long Actor, int Binding)> Fired = new HashSet<(long, int)>();
    }

    public sealed partial class BattleWorld
    {
        public const int PassiveTriggerLimit = 64;
        private readonly int passiveSeed;
        private PassiveDispatcher passives;
        private int effectDepth;
        public long PassiveTriggers => passives?.Triggers ?? 0;
        internal long PassiveRegistration => passives?.Serial ?? 0;
        public int PassiveOverflows => passives?.Overflows ?? 0;
        public uint PassiveRandomState => passives?.Random.State ?? unchecked((uint)passiveSeed);

        public bool BindPassive(BattleActor actor, PassiveSpec spec)
        {
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (!CanInteract(actor, actor) || !actor.HasComponent<TimedSkillComponent>()) return false;
            passives ??= new PassiveDispatcher(this, passiveSeed);
            var component = actor.GetComponent<PassiveComponent>() ?? actor.AddComponent<PassiveComponent>();
            if (!component.Bind(spec, passives.Serial + 1)) return false;
            passives.Serial++;
            return true;
        }

        public bool UnbindPassive(BattleActor actor, int id)
        {
            if (actor == null || actor.Battle != this || !actor.TryGet(out PassiveComponent component) ||
                !component.Unbind(id)) return false;
            if (component.Count == 0) actor.RemoveComponent<PassiveComponent>();
            return true;
        }

        internal void BeginEffects() => effectDepth++;

        internal void EndEffects()
        {
            if (--effectDepth == 0) passives?.Drain();
        }

        internal void RecordDamage(BattleActor source, BattleActor victim, int before, int after, int maximum,
            bool killed, PassiveChain origin, long registeredThrough)
        {
            if (registeredThrough == 0 || passives == null || after >= before ||
                source.Battle != this || victim.Battle != this || IsFinished) return;
            passives.Enqueue(source.Id, victim.Id, before, after, maximum, killed, origin, registeredThrough);
            if (effectDepth == 0) passives.Drain();
        }

        internal void InspectPassives(Action<long, string, long> write)
        {
            if (passives == null) return;
            write(0, "PassiveRandom", passives.Random.State);
            write(0, "PassiveRoot", passives.RootSequence);
            write(0, "PassiveTriggers", passives.Triggers);
            write(0, "PassiveOverflows", passives.Overflows);
        }

        private sealed class PassiveDispatcher
        {
            // Values survive pooled DamageEvent reuse, death and subsequent hits in the same skill.
            private readonly struct Notice
            {
                public readonly long Source, Victim, RegisteredThrough;
                public readonly int Before, After, Maximum;
                public readonly bool Killed;
                public readonly PassiveChain Origin;

                public Notice(long source, long victim, int before, int after, int maximum, bool killed,
                    long serial, PassiveChain origin)
                {
                    Source = source;
                    Victim = victim;
                    Before = before;
                    After = after;
                    Maximum = maximum;
                    Killed = killed;
                    RegisteredThrough = serial;
                    Origin = origin;
                }
            }

            private readonly struct Candidate
            {
                public readonly long Owner, Other;
                public readonly PassiveComponent.Binding Binding;

                public Candidate(long owner, long other, PassiveComponent.Binding binding)
                {
                    Owner = owner;
                    Other = other;
                    Binding = binding;
                }

                public bool Before(Candidate other)
                {
                    var a = Binding.Spec;
                    var b = other.Binding.Spec;
                    if (a.Priority != b.Priority) return a.Priority < b.Priority;
                    if (a.Id != b.Id) return a.Id < b.Id;
                    return Owner < other.Owner;
                }
            }

            private readonly BattleWorld world;
            private readonly Queue<Notice> roots = new Queue<Notice>();
            private readonly Queue<Notice> children = new Queue<Notice>();
            private readonly List<Candidate> candidates = new List<Candidate>();
            private PassiveChain reusable = new PassiveChain();
            internal PassiveChain Current { get; private set; }
            internal readonly BattleRandom Random;
            internal long Serial, RootSequence, Triggers;
            internal int Overflows;

            internal PassiveDispatcher(BattleWorld world, int seed)
            {
                this.world = world;
                Random = new BattleRandom(seed);
            }

            internal void Enqueue(long source, long victim, int before, int after, int maximum, bool killed,
                PassiveChain origin, long registeredThrough)
            {
                var notice = new Notice(source, victim, before, after, maximum, killed, registeredThrough, origin ?? Current);
                if (Current == null) roots.Enqueue(notice);
                else if (!Current.Overflow) children.Enqueue(notice);
            }

            internal void Drain()
            {
                if (Current != null || roots.Count == 0) return;
                try
                {
                    while (roots.Count > 0 && !world.IsFinished)
                    {
                        var root = roots.Dequeue();
                        Current = root.Origin;
                        if (Current == null)
                        {
                            if (reusable.Retained) reusable = new PassiveChain();
                            reusable.Id = ++RootSequence;
                            reusable.Fired.Clear();
                            reusable.Overflow = false;
                            Current = reusable;
                        }
                        Dispatch(root);
                        while (children.Count > 0 && !world.IsFinished) Dispatch(children.Dequeue());
                    }
                }
                finally
                {
                    Current = null;
                    roots.Clear();
                    children.Clear();
                    candidates.Clear();
                }
            }

            private void Dispatch(in Notice hit)
            {
                if (Current.Overflow) return;
                candidates.Clear();
                Collect(hit, hit.Victim, hit.Source, PassiveEvent.AfterDamageTaken);
                Collect(hit, hit.Source, hit.Victim, PassiveEvent.AfterDamageDealt);
                if (hit.Killed) Collect(hit, hit.Source, hit.Victim, PassiveEvent.OnKill);
                for (int i = 0; i < candidates.Count && !world.IsFinished; i++)
                {
                    var next = candidates[i];
                    var binding = next.Binding;
                    var spec = binding.Spec;
                    if (!binding.Active || !world.TryGetActor(next.Owner, out var owner) || !owner.Alive ||
                        !owner.TryGet(out PassiveComponent component) || !component.Enable) continue;
                    var target = owner;
                    if (!spec.Skill.Friendly && (!world.TryGetActor(next.Other, out target) || !target.Alive ||
                        !TargetSystem.CanAimAtUnit(owner, target, spec.Skill))) continue;
                    var key = (next.Owner, spec.Id);
                    if (Current.Fired.Contains(key)) continue;
                    if (Current.Fired.Count >= PassiveTriggerLimit)
                    {
                        Current.Overflow = true;
                        Overflows++;
                        world.root.ErrorLog(new InvalidOperationException(
                            $"Passive budget exceeded: root={Current.Id}, actor={next.Owner}, binding={spec.Id}."));
                        return;
                    }
                    if (spec.ChanceBp < 10000 && Random.Next(10000) >= spec.ChanceBp) continue;
                    Current.Fired.Add(key);
                    binding.ReadyAt = world.TickNumber + spec.CooldownTicks;
                    Triggers++;
                    EffectExecutor.Execute(world, owner, target, spec.Skill, 100);
                }
            }

            private void Collect(in Notice hit, long ownerId, long otherId, PassiveEvent trigger)
            {
                if (!world.TryGetActor(ownerId, out var owner) || !owner.Alive ||
                    !owner.TryGet(out PassiveComponent component) || !component.Enable) return;
                var bindings = component.Bindings;
                for (int i = 0; i < bindings.Count; i++)
                {
                    var binding = bindings[i];
                    var spec = binding.Spec;
                    if (spec.Event != trigger || binding.Registered > hit.RegisteredThrough ||
                        binding.ReadyAt > world.TickNumber || spec.ChanceBp == 0 ||
                        hit.Origin != null && !spec.AllowTriggered) continue;
                    if (spec.Condition == PassiveCondition.CrossBelowHP)
                    {
                        long threshold = (long)hit.Maximum * spec.ThresholdBp;
                        if (hit.After <= 0 || (long)hit.Before * 10000 < threshold ||
                            (long)hit.After * 10000 >= threshold) continue;
                    }
                    var candidate = new Candidate(ownerId, otherId, binding);
                    int at = candidates.Count;
                    while (at > 0 && candidate.Before(candidates[at - 1])) at--;
                    candidates.Insert(at, candidate);
                }
            }
        }
    }
}
