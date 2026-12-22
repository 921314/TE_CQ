using EGamePlay.Combat;
using GameConfig;
using GameLogic;
using Luban;
using System.Text.Json;

static class StageRunner
{
    internal readonly record struct Outcome(long Tick, int Hp, int Kills, DuelResult Result);

    public static Tables LoadTables(string? directory = null)
    {
        var root = directory ?? Path.Combine(AppContext.BaseDirectory, "Configs");
        var buffers = new Dictionary<string, ByteBuf>();
        string current = "";
        ByteBuf Read(string name)
        {
            current = Path.Combine(root, name + ".bytes");
            var buffer = new ByteBuf(File.ReadAllBytes(current));
            // Reject impossible counts before the generated reader reserves a collection.
            int count = buffer.ReadSize();
            if (count < 0 || count > buffer.Remaining)
                throw new InvalidDataException($"{name}: invalid row count {count}");
            buffer.ReaderIndex = 0;
            buffers.Add(name, buffer);
            return buffer;
        }

        var tables = new Tables(Read);
        try
        {
            // Load in reference order so a malformed row can be attributed to its input file.
            _ = tables.TbBattleSkill;
            _ = tables.TbBattleUnit;
            _ = tables.TbBattleStage;
            _ = tables.TbBattleWave;
            _ = tables.TbBattleBuff;
            _ = tables.TbBattleSkillEffect;
            _ = tables.TbBattlePassive;
        }
        catch (Exception e) when (e is SerializationException or ArgumentException or IndexOutOfRangeException)
        {
            throw new InvalidDataException($"Cannot decode {current}: {e.Message}", e);
        }
        foreach (var (name, buffer) in buffers)
            if (buffer.Remaining != 0)
                throw new InvalidDataException($"{name}.bytes: {buffer.Remaining} unread bytes, check schema and export");
        buffers.Clear();
        return tables;
    }

    public static BattleSetup Load(int stageId, string? directory = null) =>
        BattleConfigMapper.Read(LoadTables(directory), stageId);

    public static BattleReplay ReadRecording(string path) =>
        JsonSerializer.Deserialize<BattleReplay>(File.ReadAllText(path),
            new JsonSerializerOptions { IncludeFields = true }) ?? throw new InvalidDataException("Empty recording");

    public static void PlayRecording(string path, string? directory)
    {
        var recording = ReadRecording(path);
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

    public static Outcome Compare(BattleSetup setup, BattleReplay? recording = null, bool autoCast = true)
    {
        Outcome? baseline = null;
        foreach (int speed in new[] { 1, 2, 4, 8 })
        {
            using var session = BattleSession.Create(setup, 20261215, recording);
            session.Speed = speed;
            while (session.Result == DuelResult.Playing)
            {
                if (autoCast && session is WaveBattle waves && waves.CanCast) waves.RequestBlast();
                // Record the reference strategy at tick boundaries. Play it back
                // using a real display cadence that can advance several ticks at once.
                session.Advance(speed == 1 ? 1.0 / setup.TickRate : 1.0 / 60);
            }
            if (session is WaveBattle reference && recording == null) recording = reference.CaptureReplay();
            int kills = session is WaveBattle match ? match.Kills : (session.Monster.Health == 0 ? 1 : 0);
            var result = new Outcome(session.Tick, session.Hero.Health, kills, session.Result);
            baseline ??= result;
            if (baseline != result)
                throw new InvalidOperationException($"Stage {setup.StageId} at {speed}x: expected {baseline}, got {result}");
            Console.WriteLine($"{speed}x ticks={session.Tick} hp={session.Hero.Health} kills={kills} result={session.Result}");
        }
        return baseline ?? throw new InvalidOperationException("No stage simulation ran");
    }
}
