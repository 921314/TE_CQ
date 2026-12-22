using EGamePlay.Combat;
using GameLogic;

static partial class Checks
{
    // Versioned observations from TE_EC a0a46046. Only update alongside a reviewed behavior change.
    public static bool CheckBaseline(string? directory)
    {
        var tables = StageRunner.LoadTables(directory);
        var waves = BattleConfigMapper.Read(tables, BattleConfigMapper.Waves);
        var duel = BattleConfigMapper.Read(tables, BattleConfigMapper.Duel);
        var recording = StageRunner.ReadRecording(Path.Combine(AppContext.BaseDirectory, "Fixtures", "wave-v1.json"));
        var differences = new List<string>();
        void Compare<T>(string name, T expected, T actual)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual))
                differences.Add($"{name}: expected {expected}, got {actual}");
        }

        Compare("stage 1", new StageRunner.Outcome(351, 927, 9, DuelResult.Victory), StageRunner.Compare(waves));
        Compare("stage 2", new StageRunner.Outcome(251, 142, 1, DuelResult.Victory), StageRunner.Compare(duel));
        Compare("stage 1 idle", new StageRunner.Outcome(378, 0, 5, DuelResult.Defeat),
            StageRunner.Compare(waves, autoCast: false));
        using var live = new WaveBattle(recording.Seed, waves);
        var current = live.CaptureReplay();
        Compare("stage 1 rules", recording.RulesVersion, current.RulesVersion);
        Compare("stage 1 config", recording.ConfigId, current.ConfigId);
        if (recording.RulesVersion == current.RulesVersion && recording.ConfigId == current.ConfigId)
        {
            Compare("wave-v1.json", new StageRunner.Outcome(369, 972, 9, DuelResult.Victory),
                StageRunner.Compare(waves, recording));
        }
        else Console.WriteLine("wave-v1.json incompatible with this configuration");

        var attacks = new[] { waves.Hero, duel.Hero }.Concat(waves.Waves.Concat(duel.Waves).Select(w => w.Enemy))
            .Select(unit => unit.AttackSpec).ToArray();
        var skills = attacks.Append(waves.ActiveSpec).OrderBy(s => s.Id).ToArray();
        Compare("default slot IDs", "1001,1002,1003,1004,1101,2001,2002", string.Join(",", skills.Select(s => s.Id)));
        Compare("default slot effect count", 11, skills.Sum(s => s.EffectCount));
        Compare("legacy slots", 0, skills.Count(s => s.Legacy));
        var blast = waves.ActiveSpec;
        Compare("stage 1 active ID", 1101, blast.Id);
        if (blast.Id == 1101)
        {
            Compare("Skill 1101 damage", 145, blast[0].Value);
            Compare("Skill 1101 effect count", 3, blast.EffectCount);
            if (blast.EffectCount == 3)
            {
                Compare("Skill 1101 leech bp", 1500L, blast[1].RatioBp);
                Compare("Skill 1101 freeze duration", 30, blast[2].Buff.Duration);
            }
        }
        foreach (var attack in attacks)
        {
            var expected = attack.Id switch
            {
                1001 or 2001 => 50,
                1002 => 46,
                1003 => 52,
                1004 => 58,
                2002 => 82,
                _ => -1
            };
            if (expected < 0) continue; // The changed slot list is already reported.
            var basis = attack.Id is 1001 or 2001 ? ValueBasis.BasicAttack : ValueBasis.Flat;
            Compare($"Skill {attack.Id} basis", basis, attack[0].Basis);
            Compare($"Skill {attack.Id} crit", true, attack[0].CanCrit);
            using var world = new BattleWorld(12);
            var stats = new ActorStats { MaxHealth = 500, Attack = 200, Defense = 600 };
            var source = world.SpawnWithSkill(stats, attack);
            var victim = world.SpawnWithSkill(stats, attack);
            source.SetTeam(1);
            victim.SetTeam(2);
            Require(world.TryCast(source, victim), $"Skill {attack.Id} cast rejected");
            for (int i = 0; i < attack.HitDelayTicks; i++) world.Step();
            Compare($"Skill {attack.Id} HP loss", expected, 500 - victim.CurrentHealth.Value);
        }
        var drain = duel.Hero.AttackSpec;
        Compare("stage 2 primary ID", 2001, drain.Id);
        if (drain.Id == 2001)
        {
            Compare("Skill 2001 effect count", 3, drain.EffectCount);
            if (drain.EffectCount == 3)
            {
                Compare("Skill 2001 leech bp", 1000L, drain[1].RatioBp);
                Compare("Skill 2001 flat bonus", 15, drain[2].Value);
                Compare("Skill 2001 duration", 25, drain[2].Buff.Duration);
            }
        }
        if (differences.Count == 0)
        {
            // The historical settlement assertions require the original slot layout.
            try
            {
                CheckIceBlast(blast);
                CheckDrain(drain);
            }
            catch (InvalidOperationException error)
            {
                differences.Add($"default skill settlement: {error.Message}");
            }
        }
        foreach (var change in differences) Console.Error.WriteLine($"Baseline drift: {change}");
        if (differences.Count == 0) Console.WriteLine("Baseline passed: a0a46046 stages, idle, skills and wave-v1.json");
        return differences.Count == 0;
    }

    public static bool CheckArmyBaseline(Duel duel)
    {
        var army = ArmyCheck.Run(duel, 10000, spatial: false);
        var spatial = ArmyCheck.Run(duel, 10000, spatial: true);
        var expectedArmy = new ArmyCheck.Result(266, 4034, 0, 12149397, 608263, 12343131449656413486UL, 0, 0, 0, 0);
        var expectedSpatial = new ArmyCheck.Result(456, 0, 10, 14016276, 584470, 8973653040347309350UL,
            1272235, 8986, 4948, 132997);
        if (army != expectedArmy) Console.Error.WriteLine($"Army baseline drift: expected {expectedArmy}, got {army}");
        if (spatial != expectedSpatial) Console.Error.WriteLine($"Spatial baseline drift: expected {expectedSpatial}, got {spatial}");
        return army == expectedArmy && spatial == expectedSpatial;
    }
}
