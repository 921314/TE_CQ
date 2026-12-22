using EGamePlay.Combat;

static partial class Checks
{
    public static void CheckHits()
    {
        CheckSpace();
        CheckNestedArea();
        CheckDeathDuringArea();
        CheckAimAndReach();
        CheckLineBoundary();
        CheckPierceOrder();
        CheckRepeatedShot();
        Console.WriteLine("Hits: nested circle 3/3 + line 1/1, death, unit/point aim, line bounds, sweep, splash and pierce passed");
    }

    private static BattleActor HitUnit(BattleWorld world, int team, int x, int y = 0, int radius = 5)
    {
        var actor = world.Spawn(new ActorStats { MaxHealth = 100, Attack = 10 }, Delivery(8200));
        actor.SetTeam(team);
        world.Space.Place(actor, new BattlePoint(x, y), radius);
        return actor;
    }

    private static void CheckNestedArea()
    {
        using var world = new BattleWorld(11);
        var source = HitUnit(world, 1, -100);
        var other = HitUnit(world, 1, 300, -100);
        var first = HitUnit(world, 2, 20);
        var second = HitUnit(world, 2, 40);
        var third = HitUnit(world, 2, 60);
        var remote = HitUnit(world, 2, 300);
        var circle = Delivery(8201);
        circle.AreaRadius = 35;
        var outer = SkillSpec.Compose(circle, false, EffectSpec.Damage(10, 11));
        var line = Delivery(8202);
        line.LineWidth = 10;
        var inner = SkillSpec.Compose(line, false, EffectSpec.Damage(10, 7));
        var order = new List<long>();
        bool nested = false;
        source.ListenActionPoint(ActionPointType.PostCauseDamage, action =>
        {
            order.Add(((DamageEvent)action).Target.Id);
            if (nested) return;
            // Fire the second slot synchronously inside the first hit, without a nested world tick.
            nested = world.TryCastAtSpec(other, new BattlePoint(300, 100), inner);
            other.GetComponent<TimedSkillComponent>().Update();
        });
        Require(world.TryCastAtSpec(source, new BattlePoint(40, 0), outer), "Outer cast rejected");
        world.Step();
        Require(nested && remote.CurrentHealth.Value == 93, "Nested line missed");
        Require(order.SequenceEqual(new[] { third.Id, second.Id, first.Id }) && world.AreaHits == 4,
            $"Nested line interrupted outer circle: {order.Count}/3 outer targets, {world.AreaHits}/4 total hits");
        Require(first.CurrentHealth.Value == 89 && second.CurrentHealth.Value == 89 &&
            third.CurrentHealth.Value == 89, "Outer damage duplicated or lost");
        Require(world.TryCastAtSpec(source, new BattlePoint(-500, 0), outer), "Empty circle rejected");
        world.Step();
        Require(world.AreaHits == 4, "Previous candidates survived an empty query");
    }

    private static void CheckDeathDuringArea()
    {
        using var world = new BattleWorld(15);
        var caster = HitUnit(world, 1, -100);
        var untouched = HitUnit(world, 2, 20);
        var counter = HitUnit(world, 2, 40);
        var doomed = HitUnit(world, 2, 60);
        var opener = HitUnit(world, 2, 80);
        opener.ListenActionPoint(ActionPointType.PostReceiveDamage, _ => doomed.CurrentHealth.SetDie());
        counter.ListenActionPoint(ActionPointType.PostReceiveDamage, _ => caster.CurrentHealth.SetDie());
        var data = Delivery(8207);
        data.AreaRadius = 100;
        var circle = SkillSpec.Compose(data, false, EffectSpec.Damage(10, 10));
        Require(world.TryCastAtSpec(caster, default, circle), "Death test cast rejected");
        world.Step();
        Require(doomed.IsDisposed && caster.IsDisposed && world.AreaHits == 2 &&
            counter.CurrentHealth.Value == 90 && untouched.CurrentHealth.Value == 100,
            "Area failed to skip a retired victim or continued after the caster died");
    }

    private static void CheckAimAndReach()
    {
        using var world = new BattleWorld(12);
        var source = HitUnit(world, 1, 0);
        var target = HitUnit(world, 2, 105);
        var distant = HitUnit(world, 2, 106);
        var data = Delivery(8203);
        data.HitDelayTicks = data.CooldownTicks = 2;
        data.Range = 100;
        data.AreaRadius = 12;
        var skill = SkillSpec.Compose(data, false, EffectSpec.Damage(10, 8));
        Require(!world.TryCastAtSpec(source, target.Point, skill) && !world.TryCastSpec(source, distant, skill),
            "Point aim borrowed a unit radius or accepted an out-of-range target");
        Require(world.TryCastSpec(source, target, skill), "Unit radius missing at reach boundary");
        world.Step();
        world.Space.Place(target, new BattlePoint(180, 0), 5);
        world.Step();
        Require(target.CurrentHealth.Value == 92 && distant.CurrentHealth.Value == 100, "Unit lock lost at release");
        Require(world.TryCastAtSpec(source, new BattlePoint(100, 0), skill), "Exact point reach rejected");
        world.Step();
        world.Space.Place(target, new BattlePoint(117, 0), 5);
        world.Space.Place(distant, new BattlePoint(118, 0), 5);
        world.Step();
        Require(target.CurrentHealth.Value == 84 && distant.CurrentHealth.Value == 100,
            "Ground target moved or splash boundary changed");
        data.Id = 8204;
        data.Range = data.AreaRadius = 0;
        var single = SkillSpec.Compose(data, false, EffectSpec.Damage(10, 10));
        Require(!world.TryCastAtSpec(source, target.Point, single) && world.TryCastSpec(source, target, single),
            "Single hit must require a unit");
        world.Step();
        target.CurrentHealth.SetDie();
        world.Step();
        Require(target.IsDisposed && distant.CurrentHealth.Value == 100, "Dead lock retargeted a single hit");
    }

    private static void CheckLineBoundary()
    {
        using var world = new BattleWorld(13);
        var source = HitUnit(world, 1, 0);
        var edge = HitUnit(world, 2, 80, 15);
        var outside = HitUnit(world, 2, 80, 16);
        var behind = HitUnit(world, 2, -1);
        var data = Delivery(8205);
        data.LineWidth = 20;
        data.Range = 100;
        var line = SkillSpec.Compose(data, false, EffectSpec.Damage(10, 10));
        Require(world.TryCastAtSpec(source, new BattlePoint(10, 0), line), "Short line aim rejected");
        world.Step();
        Require(edge.CurrentHealth.Value == 90 && outside.CurrentHealth.Value == 100 &&
            behind.CurrentHealth.Value == 100, "Line length, half width or direction incorrect");
        Require(world.TryCastAtSpec(source, source.Point, line), "Zero direction rejected");
        world.Step();
        Require(world.AreaHits == 1, "Zero direction should produce an empty line");
    }

    private static void CheckPierceOrder()
    {
        using var world = new BattleWorld(14);
        var source = HitUnit(world, 1, 0);
        var lowId = HitUnit(world, 2, 50);
        var highId = HitUnit(world, 2, 50);
        var last = HitUnit(world, 2, 92);
        var data = Delivery(8206);
        data.Range = 100;
        data.ProjectileSpeed = 50;
        data.Pierce = 2;
        data.FalloffPercent = 40;
        data.MinimumPercent = 30;
        var shot = SkillSpec.Compose(data, false, EffectSpec.Damage(10, 20));
        Require(world.TryCastAtSpec(source, new BattlePoint(10, 0), shot), "Pierce cast rejected");
        world.Step();
        Require(lowId.CurrentHealth.Value == 80 && highId.CurrentHealth.Value == 88 &&
            world.Collisions == 2 && world.ProjectileCount == 1, "Tied contacts or piercing order changed");
        world.Step();
        Require(world.Collisions == 3 && world.ProjectileCount == 0 && last.CurrentHealth.Value == 94 &&
            lowId.CurrentHealth.Value == 80 && highId.CurrentHealth.Value == 88,
            "Cross-tick exclusion, extended range or minimum damage changed");
    }

    private static void CheckRepeatedShot()
    {
        using var world = new BattleWorld(16);
        var caster = HitUnit(world, 1, 0);
        var first = HitUnit(world, 2, 50);
        var second = HitUnit(world, 2, 150);
        var data = Delivery(8208);
        data.Range = data.ProjectileSpeed = 200;
        data.AreaRadius = 15;
        data.Pierce = 1;
        data.FalloffPercent = 50;
        data.Repeats = 1;
        data.RepeatDelay = 2;
        var shot = SkillSpec.Compose(data, false, EffectSpec.Damage(10, 10));
        Require(shot.Delivery == SkillDelivery.Projectile && shot.Shape == HitShape.Circle &&
            world.TryCastAtSpec(caster, new BattlePoint(100, 0), shot), "Repeated splash cast rejected");
        for (int i = 0; i < 5; i++) world.Step();
        Require(world.Shots == 2 && world.Collisions == 4 && world.AreaHits == 4 &&
            first.CurrentHealth.Value == 80 && second.CurrentHealth.Value == 80,
            "Repeated shots shared exclusions or splash inherited direct damage falloff");
    }
}
