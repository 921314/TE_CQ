using System.Text.Json;
using EGamePlay.Combat;
using GameLogic;

static partial class Checks
{
    private readonly record struct Field(long Actor, string Name, long Value);

    private static List<Field> Snapshot(WaveBattle battle)
    {
        var fields = new List<Field>();
        battle.InspectState((id, key, value) => fields.Add(new Field(id, key, value)));
        return fields;
    }

    public static void CheckReplay()
    {
        CheckReplayRules();
        CheckReplayMatrix();
    }

    private static void CheckReplayRules()
    {
        CheckEffectFingerprint();
        CheckBuffFingerprint();
        CheckPassiveFingerprint();
    }

    public static void CheckReplayMatrix(string? directory = null)
    {
        int runs = 0;
        var tables = StageRunner.LoadTables(directory);
        var stage = tables.TbBattleStage.DataList
            .Where(row => BattleConfigMapper.ModeFor(row.Id) == BattleMode.Waves)
            .OrderBy(row => row.Id).FirstOrDefault()
            ?? throw new InvalidDataException("Replay matrix requires a wave stage");
        Console.WriteLine($"Replay stage={stage.Id}");
        foreach (int rate in new[] { 20, 25, 30 })
        {
            var setup = BattleConfigMapper.Read(tables, stage.Id);
            setup.TickRate = rate;
            var frames = new List<List<Field>>();
            using var live = new WaveBattle(20261215, setup);
            live.TickCompleted += state => frames.Add(Snapshot(state));
            live.SetMove(0, 100);
            live.SetMove(-100, 0);
            live.SelectTarget(live.EnemyAt(0).Id);
            while (live.Result == DuelResult.Playing)
            {
                if (live.Tick == 4) live.SetMove(0, 0);
                if (live.Tick == 6) live.SelectTarget(0);
                if (live.Tick == 10) live.ClearInput();
                if (live.CanCast) live.RequestBlast();
                live.Advance(1d / rate);
            }
            var options = new JsonSerializerOptions { IncludeFields = true };
            string json = JsonSerializer.Serialize(live.CaptureReplay(), options);
            var recording = JsonSerializer.Deserialize<BattleReplay>(json, options)!;
            Require(recording.Commands.Count(c => c.Type == BattleCommandType.Move && c.ExecuteTick == 1) == 1,
                "Movement was not coalesced");
            foreach (int hz in new[] { 15, 20, 24, 30, 60, 0 })
            foreach (int speed in new[] { 1, 2, 4, 8 })
            {
                using var replay = WaveBattle.Replay(setup, recording);
                replay.Speed = speed;
                int seen = 0;
                string? difference = null;
                replay.TickCompleted += state =>
                {
                    int index = seen++;
                    if (difference != null) return;
                    if (index >= frames.Count) { difference = $"Extra tick {state.Tick}"; return; }
                    var expected = frames[index];
                    var actual = Snapshot(state);
                    for (int i = 0; i < Math.Min(expected.Count, actual.Count); i++)
                    {
                        if (expected[i] == actual[i]) continue;
                        difference = $"Tick {state.Tick} expected {expected[i]}, got {actual[i]}";
                        return;
                    }
                    if (actual.Count != expected.Count) difference = $"Field count at tick {state.Tick}";
                };
                replay.SetMove(100, 100);
                Require(!replay.RequestBlast(), "Live input leaked into replay");
                int frame = 0;
                while (replay.Result == DuelResult.Playing)
                {
                    if (frame == 2)
                    {
                        long paused = replay.Tick;
                        replay.Speed = 0;
                        Require(!replay.Advance(.8) && replay.Tick == paused, "Pause advanced playback");
                        replay.Speed = speed;
                    }
                    if (hz == 0 && frame == 4) replay.Speed = speed == 8 ? 1 : 8;
                    double elapsed = hz > 0 ? 1d / hz : frame == 0 ? 1.2 : (frame % 2 == 0 ? .093 : .006);
                    long before = replay.Tick;
                    replay.Advance(elapsed);
                    Require(replay.Tick - before <= 16, "Exceeded per-frame budget");
                    if (hz == 0 && frame == 0 && live.Tick > 16)
                        Require(replay.PendingTicks >= 1, "Long frame dropped pending ticks");
                    if (difference != null) throw new InvalidOperationException($"{rate}Hz/{hz}fps/{speed}x: {difference}");
                    frame++;
                }
                Require(seen == frames.Count && replay.Tick == live.Tick && replay.Hero.Health == live.Hero.Health &&
                    replay.Result == live.Result && replay.Kills == live.Kills, "Replay end-state mismatch");
                runs++;
            }
            Console.WriteLine($"Replay {rate}Hz: ticks={live.Tick}, commands={recording.Commands.Length}, 24 runs agree");
            var invalidOrder = JsonSerializer.Deserialize<BattleReplay>(json, options)!;
            var duplicate = invalidOrder.Commands[0];
            invalidOrder.Commands = new[] { duplicate, duplicate };
            RequireRejected(setup, invalidOrder, "Duplicate sequence accepted");
            setup.Hero.Stats.MaxHealth++;
            RequireRejected(setup, recording, "Mismatched replay configuration accepted");
        }
        Console.WriteLine($"Replay matrix passed: {runs} runs, per-tick comparison");
    }

    // Keep the V2-V4 scenarios independent of live skill balance, spawn positions and passive data.
    private static BattleSetup ReplayFixture()
    {
        var setup = SessionSetup();
        setup.MaxTicks = 200;
        setup.Hero.Stats.MaxHealth = 1200;
        setup.Hero.Attack.Range = 5;
        setup.ActiveSkill = new SkillDefinition
        {
            Id = 3, FixedDamage = 10, HitDelayTicks = 1, CooldownTicks = 10, AreaRadius = 200
        };
        setup.Waves.RemoveAt(1);
        var enemy = setup.Waves[0].Enemy;
        enemy.Stats.MaxHealth = 1000;
        enemy.Attack.Range = 130;
        enemy.Attack.FixedDamage = 30;
        enemy.Attack.CooldownTicks = 4;
        return setup;
    }

    private static void CheckEffectFingerprint()
    {
        var setup = ReplayFixture();
        var delivery = new SkillDefinition
        {
            Id = setup.ActiveSkill.Id, HitDelayTicks = 1, CooldownTicks = 60, AreaRadius = 200
        };
        SkillSpec MultiHit(int amount) => SkillSpec.Compose(delivery, false,
            EffectSpec.Damage(20, amount), EffectSpec.Damage(10, 5), EffectSpec.LifeSteal(30, 10, 350));
        setup.ActiveSpec = MultiHit(15);
        using var live = new WaveBattle(123, setup);
        Require(live.RequestBlast(), "Multi-hit cast rejected");
        live.Advance(1d / setup.TickRate);
        var recording = live.CaptureReplay();
        Require(recording.RulesVersion == 2, "Multi-hit configuration received a legacy fingerprint");
        setup.ActiveSpec = MultiHit(15);
        using var replay = WaveBattle.Replay(setup, recording);
        replay.Advance(1d / setup.TickRate);
        Require(Snapshot(live).SequenceEqual(Snapshot(replay)), "Row replay state changed");
        setup.ActiveSpec = MultiHit(16);
        RequireRejected(setup, recording, "Replay accepted an edited damage row");
        setup.ActiveSpec = MultiHit(15);
        recording.RulesVersion = 1;
        RequireRejected(setup, recording, "Replay accepted an incompatible rules version");
    }

    private static void RequireRejected(BattleSetup setup, BattleReplay recording, string message)
    {
        try { using var invalid = WaveBattle.Replay(setup, recording); }
        catch (ArgumentException) { return; }
        throw new InvalidOperationException(message);
    }

    private static void CheckBuffFingerprint()
    {
        var setup = ReplayFixture();
        var delivery = new SkillDefinition
        {
            Id = setup.ActiveSkill.Id, HitDelayTicks = 1, CooldownTicks = 3, AreaRadius = 200
        };
        var status = new BuffDefinition
        {
            Id = 641, Duration = 15, StackPolicy = BuffStackPolicy.Stack, MaxStacks = 3,
            SourceScope = BuffSourceScope.PerSource, DispelType = DispelType.Debuff,
            Tags = BuffTag.PeriodicDamage, Interval = 2, PeriodicDamage = 2
        };
        SkillSpec Compose(DispelType type) => SkillSpec.Compose(delivery, false,
            EffectSpec.ApplyBuff(10, status), EffectSpec.Dispel(20, type, 1));
        setup.ActiveSpec = Compose(DispelType.Buff);
        using var live = new WaveBattle(11, setup);
        var expected = new List<List<Field>>();
        live.TickCompleted += wave => expected.Add(Snapshot(wave));
        for (int i = 0; i < 20; i++)
        {
            if (live.CanCast) live.RequestBlast();
            live.Advance(1d / setup.TickRate);
        }
        var recording = live.CaptureReplay();
        Require(recording.RulesVersion == 3 && expected.Any(t => t.Any(f => f.Name == "BuffStacks[641]" && f.Value > 1)),
            "Replay did not capture stacked statuses");
        using var replay = WaveBattle.Replay(setup, recording);
        replay.Speed = 4;
        var actual = new List<List<Field>>();
        replay.TickCompleted += wave => actual.Add(Snapshot(wave));
        for (int i = 0; i < 5; i++) replay.Advance(1d / setup.TickRate);
        Require(expected.Count == actual.Count && expected.Zip(actual).All(t => t.First.SequenceEqual(t.Second)),
            "Stack progress changed on replay");
        setup.ActiveSpec = Compose(DispelType.Debuff);
        RequireRejected(setup, recording, "Dispel category missing from replay");
        status.MaxStacks++;
        setup.ActiveSpec = Compose(DispelType.Buff);
        RequireRejected(setup, recording, "Stack limit missing from replay");
    }

    private static void CheckPassiveFingerprint()
    {
        var setup = ReplayFixture();
        var heal = SkillSpec.Passive(4150, PassiveAim.Self, EffectSpec.Heal(10, 8));
        var binding = new PassiveSpec(5150, heal, PassiveEvent.AfterDamageTaken, chanceBp: 7000, cooldownTicks: 20);
        var shield = LowHealthShield();
        setup.Hero.SetPassives(binding, shield);
        using var live = new WaveBattle(20261215, setup);
        var expected = new List<List<Field>>();
        live.TickCompleted += wave => expected.Add(Snapshot(wave));
        while (live.Result == DuelResult.Playing) live.Advance(1d / setup.TickRate);
        var recording = live.CaptureReplay();
        Require(recording.RulesVersion == 4 && expected.Any(frame => frame.Any(f => f.Name == "PassiveTriggers" && f.Value > 0)) &&
            expected.Any(frame => frame.Any(f => f.Name == "PassiveReady[5101]" && f.Value > 0)), "Missing passive replay state");
        setup.Hero.SetPassives(shield, binding);
        using var replay = WaveBattle.Replay(setup, recording);
        replay.Speed = 8;
        int seen = 0;
        bool mismatch = false;
        replay.TickCompleted += wave =>
        {
            if (seen >= expected.Count || !expected[seen].SequenceEqual(Snapshot(wave))) mismatch = true;
            seen++;
        };
        while (replay.Result == DuelResult.Playing) replay.Advance(1d / setup.TickRate);
        Require(!mismatch && seen == expected.Count, "Passive replay sequence or RNG changed at 8x");
        setup.Hero.SetPassives(shield, new PassiveSpec(5150, heal, PassiveEvent.AfterDamageTaken, chanceBp: 6999, cooldownTicks: 20));
        RequireRejected(setup, recording, "Changed trigger chance accepted");
        setup.Hero.SetPassives();
        RequireRejected(setup, recording, "Replay ignored unmounted passives");
    }
}
