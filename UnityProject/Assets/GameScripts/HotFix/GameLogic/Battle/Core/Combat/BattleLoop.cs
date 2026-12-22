using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // A match owns its entity registry, time, random stream and event subscriptions.
    public abstract class BattleLoop : IDisposable
    {
        protected readonly ECSNode root;
        private readonly bool ownsRoot;
        private bool disposed;
        private readonly List<BattleActor> retired = new List<BattleActor>();
        private readonly Dictionary<long, BattleActor> live = new Dictionary<long, BattleActor>();
        private readonly List<BattleActor> deathQueue = new List<BattleActor>();
        private bool compactSpace;
        private readonly BattleRandom critical;
        internal uint CriticalState => critical.State;
        public BattleSpace Space { get; } = new BattleSpace();
        public int RegisteredComponents => root.AllComponents.Count;
        public int ActiveActors => live.Count;
        public bool TryGetActor(long id, out BattleActor actor) => live.TryGetValue(id, out actor);
        private double pendingTicks;
        private double speed = 1;
        private bool stepping;
        public int TicksPerSecond { get; }
        public long TickNumber { get; private set; }
        public bool IsFinished { get; private set; }
        public double PendingTicks => pendingTicks;
        public BattleViewBuffer Views { get; }
        public double Speed
        {
            get => speed;
            set
            {
                if (!(value >= 0) || double.IsInfinity(value))
                    throw new ArgumentOutOfRangeException(nameof(value));
                speed = value;
            }
        }

        // Called once per simulation tick, including each tick in a fast-forward batch.
        private Action before, after;
        private Delegate[] beforeCallbacks = Array.Empty<Delegate>(), afterCallbacks = Array.Empty<Delegate>();
        public event Action BeforeStep
        {
            add { before += value; beforeCallbacks = before?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { before -= value; beforeCallbacks = before?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        public event Action AfterStep
        {
            add { after += value; afterCallbacks = after?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { after -= value; afterCallbacks = after?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        private void DispatchStep(Delegate[] callbacks)
        {
            foreach (Action callback in callbacks)
            {
                try { callback(); }
                catch (Exception e) { root.ErrorLog(e); }
            }
        }
        private Action<BattleActor> deathListeners;
        private Delegate[] deathCallbacks = Array.Empty<Delegate>();
        public event Action<BattleActor> ActorDied
        {
            add { deathListeners += value; deathCallbacks = deathListeners?.GetInvocationList() ?? Array.Empty<Delegate>(); }
            remove { deathListeners -= value; deathCallbacks = deathListeners?.GetInvocationList() ?? Array.Empty<Delegate>(); }
        }
        public abstract BattleActor Spawn(ActorStats stats, SkillDefinition skill);
        public abstract bool TryCast(BattleActor caster, BattleActor target);
        public abstract bool TryCast(BattleActor caster, BattleActor target, SkillDefinition skill);
        public abstract bool TryCastAt(BattleActor caster, BattlePoint point, SkillDefinition skill);
        public abstract int ProjectileCount { get; }
        public abstract BattlePoint ProjectileAt(int index);
        public long Shots { get; protected set; }
        public long Collisions { get; protected set; }
        public long AreaHits { get; protected set; }

        protected BattleLoop(int seed, int ticksPerSecond, bool captureViews, ECSNode host = null)
        {
            if (ticksPerSecond <= 0) throw new ArgumentOutOfRangeException(nameof(ticksPerSecond));
            TicksPerSecond = ticksPerSecond;
            if (captureViews) Views = new BattleViewBuffer();
            ownsRoot = host == null;
            root = host ?? ECSNode.CreateIsolated(seed);
            if (root.IsDisposed || root.Destroying) throw new ObjectDisposedException(nameof(host));
            if (root.HasBattleDriver) throw new InvalidOperationException("This EC world already has a battle driver.");
            root.HasBattleDriver = true;
            critical = new BattleRandom(seed ^ 0x375126ea);
        }

        public bool RollCritical(float probability)
        {
            return critical.Next(10000) < (int)Math.Round((double)probability * 10000);
        }

        private bool notifyingDeaths;
        public void Retire(BattleActor actor)
        {
            if (actor.Battle != this || !actor.MarkDead()) return;
            retired.Add(actor);
            Unregister(actor);
            actor.Views?.Record(actor, died: true);
            // Chain kills append to this queue instead of recursively entering death dispatch.
            deathQueue.Add(actor);
            if (notifyingDeaths) return;
            notifyingDeaths = true;
            try
            {
                for (int i = 0; i < deathQueue.Count; i++)
                {
                    var victim = deathQueue[i];
                    var death = new EntityDeadEvent { DeadEntity = victim };
                    victim.Publish(death);
                    root.Publish(death);
                    foreach (Action<BattleActor> handler in deathCallbacks)
                    {
                        try { handler(victim); }
                        catch (Exception e) { root.ErrorLog(e); }
                    }
                }
            }
            finally
            {
                deathQueue.Clear();
                notifyingDeaths = false;
            }
        }

        protected void Register(BattleActor actor)
        {
            if (IsFinished || actor.World != root || actor.IsDisposed || actor.Battle != null || actor.Dead)
                throw new InvalidOperationException("Invalid battle actor registration.");
            live.Add(actor.Id, actor);
            actor.Unregistered = false;
            actor.Battle = this;
            actor.Views = Views;
            Space.Track(actor);
        }

        protected void Detach(BattleActor actor)
        {
            Unregister(actor);
            actor.Views = null;
            actor.Battle = null;
            actor.SpatialIndex = -1;
            actor.Moving = false;
        }

        internal void Unregister(BattleActor actor)
        {
            if (actor.SpatialIndex < 0 || actor.Unregistered) return;
            actor.Unregistered = true;
            compactSpace = true;
            live.Remove(actor.Id);
            OnActorRemoved(actor);
        }

        protected virtual void OnActorRemoved(BattleActor actor) { }
        protected virtual void ReleaseRetired(BattleActor actor) => Entity.Destroy(actor);
        protected virtual void OnSimulationStep() { }
        protected virtual void OnWorldClosed() { }

        protected BattleActor CreateActor()
        {
            if (IsFinished) throw new InvalidOperationException("The battle has ended.");
            var actor = root.AddChild<BattleActor>();
            try
            {
                Register(actor);
                return actor;
            }
            catch
            {
                Entity.Destroy(actor);
                throw;
            }
        }

        protected bool CanInteract(BattleActor caster, BattleActor target)
        {
            if (root.IsDisposed) throw new ObjectDisposedException(GetType().Name);
            return !IsFinished && caster != null && target != null && caster.World == root && target.World == root &&
                caster.Battle == this && target.Battle == this && caster.Alive && target.Alive;
        }

        public void Step()
        {
            if (root.IsDisposed) throw new ObjectDisposedException(GetType().Name);
            if (IsFinished) return;
            if (stepping || notifyingDeaths) throw new InvalidOperationException("Nested battle steps are not supported.");
            stepping = true;
            try
            {
                TickNumber++;
                if (Views != null) Views.Tick = TickNumber;
                Space.BeginStep();
                DispatchStep(beforeCallbacks);
                Space.Move();
                root.Tick(1f / TicksPerSecond);
                OnSimulationStep();
                DispatchStep(afterCallbacks);
            }
            finally
            {
                try
                {
                    if (compactSpace)
                    {
                        for (int i = 0; i < retired.Count; i++) ReleaseRetired(retired[i]);
                        retired.Clear();
                        Space.RemoveDead();
                        compactSpace = false;
                        root.Compact();
                    }
                }
                finally { stepping = false; }
            }
        }

        // Use unscaled wall time. Only the number of whole ticks changes with speed.
        public int Advance(double elapsedSeconds, int maxSteps = 16)
        {
            if (root.IsDisposed) throw new ObjectDisposedException(GetType().Name);
            if (!(elapsedSeconds >= 0) || double.IsInfinity(elapsedSeconds))
                throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            if (maxSteps <= 0) throw new ArgumentOutOfRangeException(nameof(maxSteps));
            if (IsFinished || speed == 0) return 0;
            double total = pendingTicks + elapsedSeconds * speed * TicksPerSecond;
            if (double.IsInfinity(total)) throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
            pendingTicks = total;
            int count = 0;
            while (pendingTicks >= 1 - 1e-9 && count < maxSteps && !IsFinished && speed > 0)
            {
                pendingTicks = Math.Max(0, pendingTicks - 1);
                Step();
                count++;
            }
            return count;
        }

        public void Finish()
        {
            IsFinished = true;
            pendingTicks = 0;
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            Finish();
            before = after = null;
            beforeCallbacks = afterCallbacks = Array.Empty<Delegate>();
            deathListeners = null;
            deathCallbacks = Array.Empty<Delegate>();
            deathQueue.Clear();
            OnWorldClosed();
            Views?.Clear();
            if (ownsRoot) Entity.Destroy(root);
            else
            {
                // A borrowed host keeps its non-battle entities and attached owners.
                foreach (var actor in new List<BattleActor>(live.Values)) Entity.Destroy(actor);
                foreach (var actor in retired) ReleaseRetired(actor);
                root.Compact();
            }
            root.HasBattleDriver = false;
            retired.Clear();
            Space.Clear();
            live.Clear();
        }
    }
}
