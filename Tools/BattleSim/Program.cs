using System.Text.Json;
using EGamePlay.Combat;

if (args.Length == 1 && args[0] == "--passives")
{
    Checks.CheckPassives();
    return 0;
}

if (args.Length == 1 && args[0] == "--buffs")
{
    Checks.CheckBuffs();
    return 0;
}

if (args.Length == 1 && args[0] == "--hits")
{
    Checks.CheckHits();
    return 0;
}

if (args.Length == 1 && args[0] == "--effects")
{
    Checks.CheckEffects(checkCurrentTables: true);
    return 0;
}

if (args.Length >= 1 && args[0] == "--replay")
{
    if (args.Length > 3)
    {
        Console.Error.WriteLine("Usage: --replay [recording.json [bytes-directory]]");
        return 2;
    }
    try
    {
        if (args.Length == 1) Checks.CheckReplay();
        else StageRunner.PlayRecording(args[1], args.Length == 3 ? args[2] : null);
    }
    catch (Exception error)
    {
        Console.Error.WriteLine($"Replay: {error.Message}");
        return 1;
    }
    return 0;
}

if (args.Length == 1 && args[0] == "--ownership")
{
    Checks.CheckOwnership();
    return 0;
}

if (args.Length == 1 && args[0] == "--wave-bench")
{
    Checks.BenchmarkWaves();
    return 0;
}

if (args.Length >= 1 && args[0] == "--stage")
{
    if (args.Length < 2 || args.Length > 3 || !int.TryParse(args[1], out int id))
    {
        Console.Error.WriteLine("Usage: --stage stageId [bytes-directory]");
        return 2;
    }
    try { StageRunner.Run(id, args.Length == 3 ? args[2] : null); }
    catch (Exception e)
    {
        Console.Error.WriteLine($"Stage {id}: {e.Message}");
        return 1;
    }
    return 0;
}

if (args.Length == 1 && args[0] == "--waves")
{
    Checks.CheckWaveBattle();
    return 0;
}

if (args.Length > 0 && args[0] == "--skills")
{
    string source = args.Length > 1 ? args[1] : Path.Combine(AppContext.BaseDirectory, "scene-skills.json");
    var catalog = JsonSerializer.Deserialize<SkillCatalog>(File.ReadAllText(source), new JsonSerializerOptions { IncludeFields = true });
    Console.WriteLine("Scene skills " + (catalog ?? throw new InvalidDataException(source)).Verify());
    return 0;
}

bool spatial = args.Length > 0 && args[0] == "--spatial";
bool army = spatial || args.Length > 0 && args[0] == "--army";
if (army) args = args[1..];
int rounds = army ? 1000 : 10000;
if (args.Length > 2 || (args.Length > 0 && (!int.TryParse(args[0], out rounds) || rounds < (army ? 2 : 1))))
{
    Console.Error.WriteLine("Usage: Simulator [rounds] [duel.json] | --army|--spatial [totalUnits] [duel.json] | --waves | --wave-bench | --ownership | --replay | --skills | --effects | --hits | --buffs | --passives | --stage stageId [bytes-directory]");
    return 2;
}

string path = args.Length == 2 ? args[1] : Path.Combine(AppContext.BaseDirectory, "duel.json");
var settings = JsonSerializer.Deserialize<Duel>(File.ReadAllText(path), new JsonSerializerOptions { IncludeFields = true })
    ?? throw new InvalidDataException("Empty duel settings");
if (settings.MaxTicks <= 0) throw new InvalidDataException("MaxTicks must be positive");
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
