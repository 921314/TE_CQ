using EGamePlay.Combat;

static partial class Checks
{
    private static void CheckSessions()
    {
        var duelSetup = SessionSetup();
        duelSetup.Mode = BattleMode.Duel;
        duelSetup.MaxTicks = 100;
        duelSetup.Waves.RemoveAt(1);
        duelSetup.Waves[0].Count = 1;
        duelSetup.Waves[0].Enemy.Stats.MaxHealth = 500;
        using var duel = BattleSession.Create(duelSetup, 31);
        Require(duel is OpeningDuel, "Configured duel did not select OpeningDuel");
        duel.Speed = 0;
        Require(!duel.Advance(1) && duel.Tick == 0, "Paused duel ticked");
        duel.Speed = 8;
        duel.Advance(1);
        Require(duel.Tick == 16 && duel.PendingTicks >= 1, "Duel dropped catch-up ticks");
        duel.Dispose();
        duel.Dispose();
        bool rejected = false;
        try { duel.Advance(.05); }
        catch (ObjectDisposedException) { rejected = true; }
        Require(rejected, "Disposed session advanced");

        var setup = SessionSetup();
        using var session = BattleSession.Create(setup, 11);
        Require(session is WaveBattle, "Configured waves did not select WaveBattle");
        var wave = (WaveBattle)session;
        long first = wave.EnemyAt(0).Id, second = wave.EnemyAt(1).Id;
        Require(wave.Monster.Id == first, "Equal-distance target order changed");
        Require(!wave.SelectTarget(wave.Hero.Id) && !wave.SelectTarget(-1) && wave.SelectTarget(second),
            "Invalid manual target selection");
        wave.Advance(.05);
        Require(wave.Monster.Id == second && wave.Monster.Health == 10 && wave.EnemyAt(0).Health == 20,
            "HUD and attack target disagree");
        wave.Advance(.05);
        Require(wave.Monster.Id == first && !wave.SelectTarget(second) && wave.Kills == 1 &&
            wave.LivingEnemies == 1, "Dead target lock persisted");
        wave.Advance(.1);
        Require(wave.Wave == 1 && wave.Result == DuelResult.Playing && wave.WaveWaitTicks == 1 &&
            wave.Monster.Id == 0 && wave.Kills == 2, "Intermission settled early");
        wave.Advance(.05);
        Require(wave.Wave == 2 && wave.LivingEnemies == 1 && wave.Monster.Id != first &&
            wave.EnemyAt(1).Id == 0 && !wave.SelectTarget(first), "Smaller wave reused an obsolete target");
        wave.Advance(.05);
        Require(wave.Result == DuelResult.Victory && wave.Tick == setup.MaxTicks && wave.Kills == 3 &&
            wave.LivingEnemies == 0, "Last kill should beat timeout");

        using var batch = WaveBattle.Replay(setup, wave.CaptureReplay());
        batch.Advance(1);
        Require(batch.Tick == wave.Tick && batch.Kills == wave.Kills && batch.Result == wave.Result &&
            batch.EnemyAt(0).Id == wave.EnemyAt(0).Id && batch.EnemyAt(0).Health == 0,
            "Wave frame coalescing changed the final snapshot");
        using var gapTimeout = new WaveBattle(11, setup, maxTicks: 4);
        gapTimeout.Advance(.5);
        Require(gapTimeout.Wave == 1 && gapTimeout.Result == DuelResult.Draw && gapTimeout.Kills == 2,
            "Intermission on final tick must time out");
        using var teams = new TeamBattle(11);
        teams.World.Step();
        Require(teams.Result == DuelResult.Draw && teams.World.IsFinished, "Mutual elimination must draw");
        Console.WriteLine("Sessions: routing, pause, tie, manual lock, fallback, smaller wave, deadline and disposal passed");
    }

    private static BattleSetup SessionSetup()
    {
        var hero = new FighterSetup
        {
            Stats = new ActorStats { MaxHealth = 100 }, Radius = 5,
            Attack = new SkillDefinition { Id = 1, FixedDamage = 10, Range = 200, HitDelayTicks = 1, CooldownTicks = 1 }
        };
        var enemy = new FighterSetup
        {
            Stats = new ActorStats { MaxHealth = 20 }, Radius = 5,
            Attack = new SkillDefinition { Id = 2, FixedDamage = 1, Range = 10, HitDelayTicks = 1, CooldownTicks = 2 }
        };
        var setup = new BattleSetup
        {
            Hero = hero, Mode = BattleMode.Waves, TickRate = 20, HalfWidth = 250,
            HalfHeight = 120, MaxTicks = 6, MaxEnemies = 2
        };
        setup.Waves.Add(new WaveSetup { Count = 2, SpawnX = 80, MinY = -25, MaxY = 25, Enemy = enemy });
        setup.Waves.Add(new WaveSetup { Count = 1, SpawnX = 80, Enemy = enemy });
        return setup;
    }
}
