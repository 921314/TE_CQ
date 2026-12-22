using System;

namespace EGamePlay.Combat
{
    public enum BattleMode { Waves, Duel }
    public enum DuelResult { Playing, Victory, Defeat, Draw }

    public interface IBattleSession : IDisposable
    {
        DuelFighter Hero { get; }
        DuelFighter Monster { get; }
        DuelResult Result { get; }
        long Tick { get; }
        double Speed { get; set; }
        bool Advance(double elapsedSeconds);
    }

    // A value snapshot remains readable after the corresponding EC entity is retired.
    public readonly struct DuelFighter
    {
        public readonly long Id;
        public readonly int Health;
        public readonly int MaxHealth;
        public readonly int Shield;
        public readonly BattlePoint Position;
        public readonly long LastHitTick;

        internal DuelFighter(BattleActor actor)
        {
            Id = actor.Id;
            Health = actor.CurrentHealth.Value;
            MaxHealth = actor.CurrentHealth.MaxValue;
            Shield = actor.Shield;
            Position = actor.Point;
            LastHitTick = -1;
        }

        internal DuelFighter(DuelFighter previous, BattleViewChange change)
        {
            Id = previous.Id;
            MaxHealth = change.MaxHealth;
            Health = change.Died ? 0 : change.Health;
            Shield = change.Died ? 0 : change.Shield;
            Position = change.Position;
            LastHitTick = change.Damage > 0 ? change.LastHitTick : previous.LastHitTick;
        }
    }

    // A session owns exactly one clock and consumes the buffer once per rendered frame.
    public abstract class BattleSession : IBattleSession
    {
        protected readonly BattleWorld world;
        private readonly IDisposable owner;
        private bool disposed;

        protected BattleSession(BattleWorld world, IDisposable owner = null)
        {
            this.world = world;
            this.owner = owner ?? world;
        }

        public static BattleSession Create(BattleSetup setup, int seed, BattleReplay recording = null)
        {
            if (setup == null) throw new ArgumentNullException(nameof(setup));
            switch (setup.Mode)
            {
                case BattleMode.Waves:
                    return recording == null ? new WaveBattle(seed, setup) : WaveBattle.Replay(setup, recording);
                case BattleMode.Duel:
                    if (recording != null) throw new ArgumentException("Duel playback is unsupported.", nameof(recording));
                    return new OpeningDuel(seed, setup);
                default:
                    throw new ArgumentOutOfRangeException(nameof(setup.Mode));
            }
        }

        public DuelFighter Hero { get; protected set; }
        public DuelFighter Monster { get; protected set; }
        public DuelResult Result { get; protected set; }
        public long Tick => world.TickNumber;
        public double PendingTicks => world.PendingTicks;
        public double Speed
        {
            get => world.Speed;
            set
            {
                world.Speed = value;
                if (value == 0) OnPaused();
            }
        }

        public bool Advance(double elapsedSeconds)
        {
            if (disposed) throw new ObjectDisposedException(GetType().Name);
            if (world.Advance(elapsedSeconds, maxSteps: 16) == 0) return false;
            var changes = world.Views;
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                if (change.ActorId == Hero.Id) Hero = new DuelFighter(Hero, change);
                else ApplyEnemyChange(change);
            }
            changes.Clear();
            AfterFrame();
            return true;
        }

        protected virtual void OnPaused() { }
        protected abstract void ApplyEnemyChange(BattleViewChange change);
        protected abstract void AfterFrame();
        protected virtual void OnClose() { }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            try { OnClose(); }
            finally { owner.Dispose(); }
        }
    }
}
