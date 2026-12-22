using EGamePlay;
using EGamePlay.Combat;

static partial class Checks
{
    private static void CheckSettlement()
    {
        using var world = new BattleWorld(17, captureViews: true);
        var stats = new ActorStats { MaxHealth = 100, Attack = 10 };
        var skill = new SkillDefinition { Id = 10, FixedDamage = 130, CooldownTicks = 1, HitDelayTicks = 1 };
        var source = world.Spawn(stats, skill);
        var first = world.Spawn(stats, skill);
        var other = world.Spawn(stats, skill);
        first.Shield = 20;
        other.Shield = 50;
        int deaths = 0, errors = 0, otherHits = 0;
        world.ActorDied += _ => deaths++;
        source.World.ErrorLog = _ => errors++;
        source.ListenActionPoint(ActionPointType.PreCauseDamage, action => ((DamageEvent)action).Target = other);
        other.ListenActionPoint(ActionPointType.PreReceiveDamage, _ => otherHits++);
        int lost = 0, absorbed = 0, excess = 0;
        first.ListenActionPoint(ActionPointType.PostReceiveDamage, action =>
        {
            var hit = (DamageEvent)action;
            lost = hit.HealthDamage;
            absorbed = hit.ShieldDamage;
            excess = hit.Overkill;
        });
        world.Views.Clear();
        Require(world.TryCast(source, first), "Lethal hit");
        world.Step();
        Require(first.IsDisposed && !world.TryGetActor(first.Id, out _) && world.ActiveActors == 2 &&
            other.CurrentHealth.Value == 100 && other.Shield == 50 && otherHits == 0 && deaths == 1 &&
            lost == 100 && absorbed == 20 && excess == 10, "Damage changed targets during settlement");
        var victim = Enumerable.Range(0, world.Views.Count).Select(i => world.Views[i]).Single(v => v.Died);
        Require(victim.ActorId == first.Id && victim.Health == 0 && victim.Damage == 130, "Duplicate or wrong damage log");
        other.Shield = 130;
        world.Views.Clear();
        Require(world.TryCast(source, other), "Shield hit");
        world.Step();
        Require(other.Shield == 0 && other.CurrentHealth.Value == 100 && otherHits == 1, "Full absorption");
        Action<Entity> rescue = _ => other.CurrentHealth.Add(25);
        other.ListenActionPoint(ActionPointType.PostReceiveDamage, rescue);
        world.Views.Clear();
        Require(world.TryCast(source, other), "Rescue hit");
        world.Step();
        Require(other.Alive && other.CurrentHealth.Value == 25 && deaths == 1 && errors == 0,
            "Post-hit rescue failed");
        other.UnListenActionPoint(ActionPointType.PostReceiveDamage, rescue);
        world.Views.Clear();
        source.CurrentHealth.Minus(25);
        Require(world.Views.Count == 1 && world.Views[0].Health == 75, "No direct HP change");
        world.Views.Clear();
        source.CurrentHealth.Add(10);
        Require(world.Views.Count == 1 && world.Views[0].Health == 85, "No direct heal change");
        world.Views.Clear();
        source.CurrentHealth.SetMaxValue(125);
        source.CurrentHealth.Reset();
        Require(world.Views.Count == 1 && world.Views[0].Health == 125, "No reset notification");
        using var foreign = new BattleWorld(18);
        var stranger = foreign.Spawn(stats, skill);
        Require(!world.TryCast(source, stranger), "Cross-world cast");
        var invalid = source.AddChild<DamageEvent>();
        invalid.Target = stranger;
        bool rejected = false;
        try { invalid.Resolve(source, source.World); }
        catch (InvalidOperationException) { rejected = true; }
        Require(rejected && stranger.CurrentHealth.Value == 100, "Cross-world damage");
        Console.WriteLine("Settlement: locked target, shield, overkill, rescue, direct HP, world isolation passed");
    }
}
