using System.Diagnostics;
using EGamePlay.Combat;

static class ArmyCheck
{
    internal record Result(long Ticks, int Left, int Right, long Damage, long Healing, ulong StateHash,
        long Moves, long Shots, long Collisions, long AreaHits);

    public static Result Run(Duel config, int units, bool spatial)
    {
        // Warm the simulation and JIT independently of the reported runs.
        Simulate(config, Math.Min(units, 100), 4, false, spatial);
        Result? expected = null;
        foreach (int speed in new[] { 1, 2, 4, 8 })
        {
            var result = Simulate(config, units, speed, true, spatial);
            expected ??= result;
            if (result != expected) throw new InvalidOperationException($"Different outcome at {speed}x: {result}");
        }
        Console.WriteLine($"All speeds agree: {expected}");
        return expected ?? throw new InvalidOperationException("No army simulation ran");
    }

    private static Result Simulate(Duel config, int units, int speed, bool report, bool spatial)
    {
        using var match = new TeamBattle(config.Seed, config.TicksPerSecond, config.MaxTicks);
        var snapshots = new SpatialScenario.Snapshot[units];
        var indices = new Dictionary<long, int>(units);
        var world = match.World;
        world.Speed = speed;
        for (int i = 0; i < units; i++)
        {
            var fighter = i % 2 == 0 ? config.Hero : config.Opponent;
            var actor = spatial ? SpatialScenario.Add(match, i, units, fighter.Stats, fighter.Skill) :
                match.Add(i % 2 == 0, fighter.Stats, fighter.Skill, i / 2 % Math.Max(1, fighter.Skill.CooldownTicks));
            snapshots[i] = new SpatialScenario.Snapshot(actor);
            indices.Add(actor.Id, i);
        }

        long damage = 0, healing = 0;
        int frames = 0, deaths = 0, maxChanges = 0;
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        var timer = Stopwatch.StartNew();
        while (!world.IsFinished)
        {
            // A synthetic 60 Hz display clock. Never sleep while benchmarking logic.
            world.Advance(1.0 / 60);
            frames++;
            maxChanges = Math.Max(maxChanges, world.Views.Count);
            for (int i = 0; i < world.Views.Count; i++)
            {
                var change = world.Views[i];
                snapshots[indices[change.ActorId]].Apply(change);
                damage += change.Damage;
                healing += change.Healing;
                if (change.Died) deaths++;
            }
            world.Views.Clear();
        }
        timer.Stop();
        allocated = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (maxChanges > units || deaths != units - match.LeftAlive - match.RightAlive)
            throw new InvalidOperationException("Inconsistent presentation snapshots.");

        if (world.Space.Count != match.LeftAlive + match.RightAlive || world.ActiveActors != world.Space.Count)
            throw new InvalidOperationException("Stale entities after combat");
        ulong hash = SpatialScenario.StateHash(snapshots, world);
        if (report)
            Console.WriteLine($"{units} units {speed}x frames={frames} ticks={world.TickNumber} " +
                $"loopMs={timer.Elapsed.TotalMilliseconds:F2} meanMsPerTick={timer.Elapsed.TotalMilliseconds / world.TickNumber:F3} " +
                $"allocatedKiB={allocated / 1024.0:F1} maxChanges={maxChanges} deaths={deaths}");
        return new Result(world.TickNumber, match.LeftAlive, match.RightAlive, damage, healing, hash,
            world.Space.Moves, world.Shots, world.Collisions, world.AreaHits);
    }
}
