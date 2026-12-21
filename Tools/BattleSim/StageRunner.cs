using EGamePlay.Combat;
using GameConfig;
using GameLogic;
using Luban;

static class StageRunner
{
    public static BattleSetup Load(int stageId, string? directory = null)
    {
        directory ??= Path.Combine(AppContext.BaseDirectory, "Configs");
        var tables = new Tables(name => new ByteBuf(File.ReadAllBytes(Path.Combine(directory, name + ".bytes"))));
        return BattleConfigMapper.Read(tables, stageId);
    }

    public static void Run(int id, string? directory)
    {
        var setup = Load(id, directory);
        Console.WriteLine($"Stage={id} HP={setup.Hero.Stats.MaxHealth} waves={setup.Waves.Count} " +
            $"maxEnemies={setup.MaxEnemies} damage={setup.ActiveSkill.FixedDamage} prefab={setup.Hero.Prefab}");
        (long Tick, int Hp, int Kills, DuelResult Result)? baseline = null;
        foreach (int speed in new[] { 1, 2, 4, 8 })
        {
            using IBattleSession session = id == BattleConfigMapper.Duel
                ? new OpeningDuel(20261215, setup) : new WaveBattle(20261215, setup);
            session.Speed = speed;
            while (session.Result == DuelResult.Playing)
            {
                if (session is WaveBattle waves && waves.CanCast) waves.RequestBlast();
                session.Advance(1.0 / ((double)setup.TickRate * speed));
            }
            int kills = session is WaveBattle match ? match.Kills : (session.Monster.Health == 0 ? 1 : 0);
            var result = (session.Tick, session.Hero.Health, kills, session.Result);
            baseline ??= result;
            if (baseline != result) throw new InvalidOperationException($"Stage mismatch at {speed}x");
            Console.WriteLine($"{speed}x ticks={session.Tick} hp={session.Hero.Health} kills={kills} result={session.Result}");
        }
    }
}
