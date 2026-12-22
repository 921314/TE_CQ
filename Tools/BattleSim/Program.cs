using System.Text.Json;
using EGamePlay.Combat;

try
{
    switch (args)
    {
        case ["--mechanics"]:
            Checks.CheckMechanics();
            return 0;
        case ["--passives"]:
            Checks.CheckPassives();
            return 0;
        case ["--buffs"]:
            Checks.CheckBuffs();
            return 0;
        case ["--hits"]:
            Checks.CheckHits();
            return 0;
        case ["--ownership"]:
            Checks.CheckOwnership();
            return 0;
        case ["--waves"]:
            Checks.CheckWaveBattle();
            return 0;
        case ["--config" or "--effects", ..] when args.Length <= 2:
            if (args[0] == "--effects") Checks.CheckEffects();
            Checks.CheckConfig(args.ElementAtOrDefault(1));
            return 0;
        case ["--baseline", ..] when args.Length <= 2:
            return Checks.CheckBaseline(args.ElementAtOrDefault(1)) ? 0 : 3;
        case ["--army-baseline"]:
            return Checks.CheckArmyBaseline(ReadDuel()) ? 0 : 3;
        case ["--armies", var size] when int.TryParse(size, out var units) && units >= 2:
            var config = ReadDuel();
            ArmyCheck.Run(config, units, spatial: false);
            ArmyCheck.Run(config, units, spatial: true);
            return 0;
        case ["--wave-bench", ..] when args.Length <= 2:
            Checks.BenchmarkWaves(args.ElementAtOrDefault(1));
            return 0;
        case ["--matrix", ..] when args.Length <= 2:
            Checks.CheckReplayMatrix(args.ElementAtOrDefault(1));
            return 0;
        case ["--replay"]:
            Checks.CheckReplay();
            return 0;
        case ["--replay", var recording, ..] when args.Length <= 3:
            StageRunner.PlayRecording(recording, args.ElementAtOrDefault(2));
            return 0;
        case ["--stage", var stage, ..] when args.Length <= 3 && int.TryParse(stage, out var id):
            StageRunner.Run(id, args.ElementAtOrDefault(2));
            return 0;
        case ["--skills", ..] when args.Length <= 2:
            string source = args.ElementAtOrDefault(1) ?? Path.Combine(AppContext.BaseDirectory, "scene-skills.json");
            var catalog = JsonSerializer.Deserialize<SkillCatalog>(File.ReadAllText(source), new JsonSerializerOptions { IncludeFields = true });
            Console.WriteLine("Scene skills " + (catalog ?? throw new InvalidDataException(source)).Verify());
            return 0;
    }
}
catch (Exception error)
{
    string label = args[0] switch
    {
        "--replay" => "Replay",
        "--stage" => $"Stage {args[1]}",
        _ => args[0]
    };
    Console.Error.WriteLine($"{label}: {error.Message}");
    return 1;
}

static Duel ReadDuel(string? path = null)
{
    path ??= Path.Combine(AppContext.BaseDirectory, "duel.json");
    var duel = JsonSerializer.Deserialize<Duel>(File.ReadAllText(path), new JsonSerializerOptions { IncludeFields = true })
        ?? throw new InvalidDataException("Empty duel settings");
    if (duel.MaxTicks <= 0 || duel.TicksPerSecond <= 0) throw new InvalidDataException("Invalid simulation clock");
    return duel;
}

bool spatial = args.Length > 0 && args[0] == "--spatial";
bool army = spatial || args.Length > 0 && args[0] == "--army";
if (army) args = args[1..];
int rounds = army ? 1000 : 10000;
if (args.Length > 2 || (args.Length > 0 && (!int.TryParse(args[0], out rounds) || rounds < (army ? 2 : 1))))
{
    Console.Error.WriteLine("Usage: Simulator [rounds] [duel.json] | --army|--spatial [totalUnits] [duel.json] | --armies totalUnits | --army-baseline | --mechanics | --waves | --ownership | --skills [catalog.json] | --hits | --buffs | --passives | --config|--baseline|--effects|--matrix|--wave-bench [bytes-directory] | --replay [recording.json [bytes-directory]] | --stage stageId [bytes-directory]");
    return 2;
}

var settings = ReadDuel(args.ElementAtOrDefault(1));
Checks.Run();
if (army)
{
    ArmyCheck.Run(settings, rounds, spatial);
    return 0;
}

int wins = 0, losses = 0;
long ticks = 0, heroDamage = 0, opponentDamage = 0;
for (int i = 0; i < rounds; i++)
{
    using var battle = new BattleWorld(unchecked(settings.Seed + i), settings.TicksPerSecond);
    var hero = battle.Spawn(settings.Hero.Stats, settings.Hero.Skill);
    var opponent = battle.Spawn(settings.Opponent.Stats, settings.Opponent.Skill);
    hero.ListenActionPoint(ActionPointType.PostCauseDamage, action => heroDamage += ((DamageEvent)action).DamageValue);
    opponent.ListenActionPoint(ActionPointType.PostCauseDamage, action => opponentDamage += ((DamageEvent)action).DamageValue);
    while (battle.TickNumber < settings.MaxTicks && !hero.CurrentHealth.CheckDead() && !opponent.CurrentHealth.CheckDead())
    {
        battle.TryCast(hero, opponent);
        battle.TryCast(opponent, hero);
        battle.Step();
    }
    ticks += battle.TickNumber;
    if (rounds == 1)
        Console.WriteLine($"Duel complete | ticks={battle.TickNumber} hero={hero.CurrentHealth.Value} opponent={opponent.CurrentHealth.Value}");
    if (hero.CurrentHealth.CheckDead()) losses++;
    else if (opponent.CurrentHealth.CheckDead()) wins++;
}

Console.WriteLine($"Rounds={rounds} Seed={settings.Seed} Wins={wins} Losses={losses} Draws={rounds - wins - losses}");
Console.WriteLine($"WinRate={100.0 * wins / rounds:F2}% AverageSeconds={(double)ticks / rounds / settings.TicksPerSecond:F3}");
Console.WriteLine($"MeanDamageBeforeHpCap: Hero={(double)heroDamage / rounds:F2} Opponent={(double)opponentDamage / rounds:F2}");
return 0;

record Fighter(ActorStats Stats, SkillDefinition Skill);
record Duel(int Seed, int TicksPerSecond, int MaxTicks, Fighter Hero, Fighter Opponent);
