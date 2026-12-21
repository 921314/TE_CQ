using System;

namespace EGamePlay.Combat
{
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

    // Values survive EC retirement and can safely be read after the last tick.
    public readonly struct DuelFighter
    {
        public readonly long Id;
        public readonly int Health;
        public readonly int MaxHealth;
        public readonly BattlePoint Position;
        public readonly long LastHitTick;

        internal DuelFighter(BattleActor actor)
        {
            Id = actor.Id;
            Health = actor.CurrentHealth.Value;
            MaxHealth = actor.CurrentHealth.MaxValue;
            Position = actor.Point;
            LastHitTick = -1;
        }

        internal DuelFighter(DuelFighter previous, BattleViewChange change)
        {
            Id = previous.Id;
            MaxHealth = previous.MaxHealth;
            Health = change.Died ? 0 : change.Health;
            Position = change.Position;
            LastHitTick = change.Damage > 0 ? change.Tick : previous.LastHitTick;
        }
    }

    // Shared by the main scene and the standalone regression runner.
    public sealed class OpeningDuel : IBattleSession
    {
        private readonly TeamBattle match;
        public DuelFighter Hero { get; private set; }
        public DuelFighter Monster { get; private set; }
        public DuelResult Result { get; private set; }
        public long Tick => match.World.TickNumber;
        public double Speed
        {
            get => match.World.Speed;
            set => match.World.Speed = value;
        }

        public OpeningDuel(int seed, BattleSetup setup)
        {
            match = new TeamBattle(seed, setup.TickRate, setup.MaxTicks, captureViews: true);
            Hero = Spawn(true, setup.Hero, setup.Start);
            var wave = setup.Waves[0];
            Monster = Spawn(false, wave.Enemy, new BattlePoint(wave.SpawnX, wave.MinY));
        }

        private DuelFighter Spawn(bool left, FighterSetup unit, BattlePoint position)
        {
            var actor = match.Add(left, unit.Stats, unit.Attack);
            match.World.Space.Place(actor, position, unit.Radius, unit.Speed, unit.Attack.Range);
            return new DuelFighter(actor);
        }

        public bool Advance(double elapsedSeconds)
        {
            if (match.World.Advance(elapsedSeconds, maxSteps: 16) == 0) return false;
            var changes = match.World.Views;
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                if (change.ActorId == Hero.Id) Hero = new DuelFighter(Hero, change);
                else if (change.ActorId == Monster.Id) Monster = new DuelFighter(Monster, change);
            }
            changes.Clear();

            if (match.World.IsFinished)
            {
                if (match.LeftAlive > 0 && match.RightAlive == 0) Result = DuelResult.Victory;
                else if (match.RightAlive > 0 && match.LeftAlive == 0) Result = DuelResult.Defeat;
                else Result = DuelResult.Draw;
            }
            return true;
        }

        public void Dispose() => match.Dispose();
    }
}
