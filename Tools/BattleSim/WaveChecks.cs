using System.Diagnostics;
using EGamePlay.Combat;
using GameLogic;

static partial class Checks
{
    private static void CheckNumericAndViews()
    {
        using var world = new BattleWorld(4, captureViews: true);
        var skill = new SkillDefinition { Id = 1, HitDelayTicks = 1, CooldownTicks = 2, FixedDamage = 10 };
        var source = world.Spawn(new ActorStats { MaxHealth = 100 }, skill);
        var victim = world.Spawn(new ActorStats { MaxHealth = 100 }, skill);
        world.Space.Place(victim, new BattlePoint(0, 0), 10, 5);
        world.Space.MoveTo(victim, new BattlePoint(100, 0));
        Require(world.TryCast(source, victim), "Hit for merged snapshot");
        world.Advance(.25);
        var change = Enumerable.Range(0, world.Views.Count).Select(i => world.Views[i]).Single(v => v.ActorId == victim.Id);
        Require(change.Position.X == 25 && change.Damage == 10 && change.Health == 90 &&
            change.Tick == 5 && change.LastHitTick == 1, "Hit tick overwritten by movement");
        foreach (int hp in new[] { 16777215, 16777217, 100000000, int.MaxValue })
        {
            var unit = world.Spawn(new ActorStats { MaxHealth = hp }, skill);
            unit.CurrentHealth.Minus(1);
            Require(unit.CurrentHealth.MaxValue == hp && unit.CurrentHealth.Value == hp - 1, $"HP lost precision at {hp}");
            unit.CurrentHealth.Add(1);
            Require(unit.CurrentHealth.Value == hp, "HP restore");
            unit.CurrentHealth.Minus(123);
            unit.CurrentHealth.Add(int.MaxValue);
            Require(unit.CurrentHealth.Value == hp, "Healing overflow");
            unit.CurrentHealth.SetDie();
            Require(unit.Dead && !world.TryGetActor(unit.Id, out _), "Large HP retirement");
        }
        var boss = world.Spawn(new ActorStats { MaxHealth = int.MaxValue }, skill);
        boss.Shield = 1;
        skill.FixedDamage = int.MaxValue;
        skill.LifeStealPercent = 100;
        source.CurrentHealth.Minus(50);
        Require(world.TryCast(source, boss, skill), "High damage cast");
        world.Step();
        Require(boss.CurrentHealth.Value == 1 && boss.Shield == 0 && source.CurrentHealth.IsFull(), "Damage overflow");
    }

    private static void CheckMovementAndInterrupt()
    {
        foreach (var (percent, step) in new[] { (0, 10), (100, 20), (-50, 5), (-100, 0) })
        {
            var setup = ContactSetup(new BuffDefinition { Id = 408, Duration = 20, SpeedPercent = percent });
            using var wave = new WaveBattle(9, setup);
            wave.Advance(.05);
            wave.SetMove(100, 0);
            wave.Advance(.05);
            Require(wave.Hero.Position.X == step, $"Move speed {percent}%");
        }
        var interrupted = ContactSetup(new BuffDefinition { Id = 409, Duration = 20, Control = 4 }, 2);
        interrupted.ActiveSkill.HitDelayTicks = 3;
        using var battle = new WaveBattle(9, interrupted);
        Require(battle.RequestBlast(), "Blast requested");
        battle.Advance(.15);
        Require(battle.BlastTick == -1 && battle.Monster.Health == battle.Monster.MaxHealth &&
            battle.CooldownTicks == interrupted.ActiveSkill.CooldownTicks - 3, "Interrupted blast produced an effect");

        var multi = ContactSetup();
        multi.Waves[0].Enemy.Stats.MaxHealth = 1;
        multi.Waves[0].GapTicks = 1;
        using var fast = new WaveBattle(1, multi);
        long old = fast.Monster.Id;
        Require(fast.RequestBlast(), "Wave transition");
        fast.Advance(.25);
        Require(fast.Wave == 2 && fast.Kills == 1 && fast.Monster.Id != old &&
            fast.Monster.Health == fast.Monster.MaxHealth && fast.Monster.Health > 0, "Snapshot leaked across waves");
    }

    private static BattleSetup ContactSetup(BuffDefinition? status = null, int hitDelay = 1)
    {
        var setup = SessionSetup();
        setup.MaxTicks = 100;
        setup.Hero.Speed = 10;
        setup.Hero.Attack.Range = 1;
        setup.ActiveSkill = new SkillDefinition
        {
            Id = 3, FixedDamage = 10, HitDelayTicks = 1, CooldownTicks = 20, AreaRadius = 30
        };
        setup.Waves[0].Count = 1;
        setup.Waves[0].SpawnX = 10;
        setup.Waves[0].MinY = 0;
        var enemy = setup.Waves[0].Enemy;
        enemy.Attack.HitDelayTicks = hitDelay;
        if (status.HasValue)
        {
            var delivery = enemy.Attack;
            delivery.FixedDamage = 0;
            enemy.AttackSpec = SkillSpec.Compose(delivery, false, EffectSpec.Damage(10, 1),
                EffectSpec.ApplyBuff(20, status.Value));
        }
        return setup;
    }

    public static void BenchmarkWaves(string? directory = null)
    {
        const int samples = 100;
        foreach (int size in new[] { 100, 1000, 2500, 5000, 10000 })
        {
            var setup = StageRunner.Load(BattleConfigMapper.Waves, directory);
            setup.MaxEnemies = setup.Waves[0].Count = size;
            setup.HalfWidth = 2500;
            setup.Waves[0].SpawnX = 2000;
            using var match = new WaveBattle(20261215, setup);
            double elapsed = 1d / setup.TickRate;
            for (int i = 0; i < 10; i++) match.Advance(elapsed);
            var timings = new double[samples];
            int gc = GC.CollectionCount(0);
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < samples; i++)
            {
                long start = Stopwatch.GetTimestamp();
                match.Advance(elapsed);
                timings[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }
            long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
            Require(match.LivingEnemies == size && match.Tick == samples + 10 &&
                match.EnemyAt(size - 1).Position.X < 2000, "Benchmark no longer exercising movement");
            Array.Sort(timings);
            Console.WriteLine($"WaveBattle n={size} samples={samples} p50={timings[49]:F3} p95={timings[94]:F3} " +
                $"mean={timings.Average():F3} ms/tick bytes={bytes} gen0={GC.CollectionCount(0) - gc}");
        }
    }
}
