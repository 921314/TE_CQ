using EGamePlay.Combat;
using GameConfig;
using GameLogic;
using Luban;
using System.Text.Json;

static class StageRunner
{
    public static BattleSetup Load(int stageId, string? directory = null)
    {
        directory ??= Path.Combine(AppContext.BaseDirectory, "Configs");
        var tables = new Tables(name => new ByteBuf(File.ReadAllBytes(Path.Combine(directory, name + ".bytes"))));
        return BattleConfigMapper.Read(tables, stageId);
    }

    public static void PlayRecording(string path, string? directory)
    {
        var recording = JsonSerializer.Deserialize<BattleReplay>(File.ReadAllText(path),
            new JsonSerializerOptions { IncludeFields = true }) ?? throw new InvalidDataException("Empty recording");
        var setup = Load(recording.StageId, directory);
        Console.WriteLine($"Replay stage={recording.StageId} seed={recording.Seed} config={recording.ConfigId}");
        Compare(setup, recording);
    }

    public static void Run(int id, string? directory)
    {
        var setup = Load(id, directory);
        var active = setup.ActiveSpec;
        int damage = active != null && active[0].Type == EffectType.Damage ? active[0].Value : 0;
        Console.WriteLine($"Stage={id} HP={setup.Hero.Stats.MaxHealth} waves={setup.Waves.Count} " +
            $"maxEnemies={setup.MaxEnemies} damage={damage} prefab={setup.Hero.Prefab}");
        Compare(setup, null);
    }

    private static void Compare(BattleSetup setup, BattleReplay? recording)
    {
        (long Tick, int Hp, int Kills, DuelResult Result)? baseline = null;
        foreach (int speed in new[] { 1, 2, 4, 8 })
        {
            using var session = BattleSession.Create(setup, 20261215, recording);
            session.Speed = speed;
            while (session.Result == DuelResult.Playing)
            {
                if (session is WaveBattle waves && waves.CanCast) waves.RequestBlast();
                // Record the reference strategy at tick boundaries. Play it back
                // using a real display cadence that can advance several ticks at once.
                session.Advance(speed == 1 ? 1.0 / setup.TickRate : 1.0 / 60);
            }
            if (session is WaveBattle reference && recording == null) recording = reference.CaptureReplay();
            int kills = session is WaveBattle match ? match.Kills : (session.Monster.Health == 0 ? 1 : 0);
            var result = (session.Tick, session.Hero.Health, kills, session.Result);
            baseline ??= result;
            if (baseline != result) throw new InvalidOperationException($"Stage mismatch at {speed}x");
            Console.WriteLine($"{speed}x ticks={session.Tick} hp={session.Hero.Health} kills={kills} result={session.Result}");
        }
    }
}
