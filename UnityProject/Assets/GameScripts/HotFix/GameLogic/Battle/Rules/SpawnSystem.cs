using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // Slots stay stable for a wave. Live references expire on death, while
    // snapshots remain addressable through the end of the presentation frame.
    internal sealed class SpawnSystem
    {
        private readonly BattleWorld world;
        private readonly BattleSetup setup;
        private readonly DuelFighter[] snapshots;
        private readonly BattleActor[] actors;
        private readonly Dictionary<long, int> slots;

        public int Wave { get; private set; }
        public int Living { get; private set; }
        public int Kills { get; private set; }
        public int Side { get; private set; }
        public long NextWaveAt { get; private set; }
        public WaveSetup Current => setup.Waves[Wave - 1];
        public bool LastWave => Wave == setup.Waves.Count;
        public BattleActor ActiveAt(int slot) => actors[slot];
        public DuelFighter SnapshotAt(int slot) => snapshots[slot];

        public SpawnSystem(BattleWorld world, BattleSetup setup)
        {
            this.world = world;
            this.setup = setup;
            snapshots = new DuelFighter[setup.MaxEnemies];
            actors = new BattleActor[setup.MaxEnemies];
            slots = new Dictionary<long, int>(setup.MaxEnemies);
        }

        public static BattleActor Spawn(BattleWorld world, FighterSetup unit, int team, BattlePoint position)
        {
            var actor = world.SpawnWithSkill(unit.Stats, unit.AttackSpec);
            actor.SetTeam(team);
            world.Space.Place(actor, position, unit.Radius, unit.Speed);
            unit.BindPassives(world, actor);
            return actor;
        }

        public bool TrySpawn(long tick, BattlePoint hero)
        {
            if (Wave > 0 && (NextWaveAt == 0 || tick < NextWaveAt || LastWave)) return false;
            NextWaveAt = 0;
            Wave++;
            Side = hero.X <= 0 ? 1 : -1;
            var wave = Current;
            Living = wave.Count;
            slots.Clear();
            Array.Clear(snapshots, 0, snapshots.Length);
            int x = wave.SpawnX * Side;
            for (int i = 0; i < wave.Count; i++)
            {
                int y = wave.Count == 1 ? wave.MinY :
                    wave.MinY + (int)(((long)wave.MaxY - wave.MinY) * i / (wave.Count - 1));
                var actor = Spawn(world, wave.Enemy, 2, new BattlePoint(x, y));
                snapshots[i] = new DuelFighter(actor);
                actors[i] = actor;
                slots.Add(actor.Id, i);
            }
            return true;
        }

        public void ScheduleNext(long tick)
        {
            if (!LastWave && Living == 0 && NextWaveAt == 0)
                NextWaveAt = tick + Math.Max(1, Current.GapTicks);
        }

        public bool TryGetSlot(long id, out int slot) =>
            slots.TryGetValue(id, out slot) && actors[slot] != null;

        public void OnDeath(BattleActor actor)
        {
            if (!TryGetSlot(actor.Id, out int slot)) return;
            actors[slot] = null;
            Living--;
            Kills++;
        }

        public void Apply(BattleViewChange change)
        {
            // Previous-wave IDs can still appear when a frame spans a wave boundary.
            if (!slots.TryGetValue(change.ActorId, out int slot)) return;
            snapshots[slot] = new DuelFighter(snapshots[slot], change);
            if (change.Died) slots.Remove(change.ActorId);
        }

        public void Clear()
        {
            Array.Clear(actors, 0, actors.Length);
            slots.Clear();
        }
    }
}
