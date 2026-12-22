using System;
using System.Collections.Generic;
using System.Linq;
using EGamePlay;
using EGamePlay.Combat;

static partial class Checks
{
    public static void CheckPassives()
    {
        CheckThreshold();
        CheckDamageTiming();
        CheckPassiveOrder();
        CheckCounters();
        CheckPassiveProbability();
        CheckPassiveBudget();
        CheckPassiveDot();
        CheckPassiveLifetime();
        CheckShieldSnapshot();
        Console.WriteLine("Passives: 400 -> 330, shield 240, ICD 300, rescue, priority, chance, chain and cleanup passed");
    }

    private static BattleActor PassiveUnit(BattleWorld world, int hp = 1200) =>
        world.Spawn(new ActorStats { MaxHealth = hp, Attack = 100 }, Delivery(4000));

    private static PassiveSpec LowHealthShield() =>
        new PassiveSpec(5101, SkillSpec.Passive(4101, PassiveAim.Self, EffectSpec.MaxHealthShield(10, 2000)),
            PassiveEvent.AfterDamageTaken, PassiveCondition.CrossBelowHP, 3000, 10000, 300, 10);

    private static void Strike(BattleWorld world, BattleActor attacker, BattleActor target, int amount)
    {
        var skill = Delivery(4001);
        skill.FixedDamage = amount;
        skill.DisableCrit = true;
        Require(world.TryCast(attacker, target, skill), "Strike rejected");
        world.Step();
    }

    private static void CheckThreshold()
    {
        using var world = new BattleWorld(64, captureViews: true);
        var attacker = PassiveUnit(world);
        var hero = PassiveUnit(world);
        var spec = LowHealthShield();
        Require(!hero.HasComponent<PassiveComponent>() && world.BindPassive(hero, spec) &&
            !world.BindPassive(hero, spec) && !world.TryCastSpec(hero, hero, spec.Skill), "Binding or passive slot");
        var component = hero.GetComponent<PassiveComponent>();
        hero.CurrentHealth.Minus(800);
        var slow = Delivery(4002);
        slow.HitDelayTicks = 3;
        slow.CooldownTicks = 10;
        Require(world.TryCast(hero, attacker, slow), "Hero windup");
        world.Views.Clear();
        Strike(world, attacker, hero, 70);
        Require(hero.CurrentHealth.Value == 330 && hero.Shield == 240 && component.CooldownRemaining(5101) == 300 &&
            hero.GetComponent<TimedSkillComponent>().TicksUntilHit == 2, "Low HP reaction or windup interference");
        Require(Enumerable.Range(0, world.Views.Count).Any(i => world.Views[i].ActorId == hero.Id &&
            world.Views[i].Shield == 240 && world.Views[i].Health == 330), "Shield snapshot missing");
        Strike(world, attacker, hero, 240);
        Strike(world, attacker, hero, 30);
        Require(hero.Shield == 0 && hero.CurrentHealth.Value == 300 && world.PassiveTriggers == 1,
            "Absorption or another hit below threshold triggered");
        hero.CurrentHealth.Add(100);
        Strike(world, attacker, hero, 40);
        Require(hero.CurrentHealth.Value == 360 && hero.Shield == 0, "Equality is not a crossing");
        while (world.TickNumber < 299) world.Step();
        Strike(world, attacker, hero, 1);
        Require(component.CooldownRemaining(5101) == 1 && hero.Shield == 0, "ICD ended early");
        hero.CurrentHealth.Add(1);
        Strike(world, attacker, hero, 1);
        Require(hero.Shield == 240 && world.PassiveTriggers == 2 && world.TickNumber == 301, "ICD exact boundary");
        Require(world.UnbindPassive(hero, 5101) && component.IsDisposed && !world.UnbindPassive(hero, 5101) &&
            world.BindPassive(hero, spec), "Unmount or remount");
        hero.Shield = 0;
        hero.CurrentHealth.Add(41);
        Strike(world, attacker, hero, 400);
        Require(hero.IsDisposed && world.PassiveTriggers == 2, "Dead owner fired");
    }

    private static void CheckDamageTiming()
    {
        using var world = new BattleWorld(65);
        var attacker = PassiveUnit(world);
        var target = PassiveUnit(world);
        var shield = SkillSpec.Passive(4102, PassiveAim.Self, EffectSpec.Shield(10, 55, EffectRecipient.Caster));
        world.BindPassive(target, new PassiveSpec(5102, shield, PassiveEvent.AfterDamageTaken));
        world.BindPassive(attacker, new PassiveSpec(5103, shield, PassiveEvent.OnKill));
        target.Shield = 20;
        Strike(world, attacker, target, 20);
        Require(world.PassiveTriggers == 0 && target.Shield == 0, "Shield-only hit emitted HP damage");
        var doubleHit = SkillSpec.Compose(Delivery(4003), false, EffectSpec.Damage(10, 30), EffectSpec.Damage(20, 40));
        Require(world.TryCastSpec(attacker, target, doubleHit), "Multi-hit cast");
        world.Step();
        Require(target.CurrentHealth.Value == 1130 && target.Shield == 55 && world.PassiveTriggers == 2,
            "A passive ran before the target effect chain finished");
        Action<Entity> rescue = _ => target.CurrentHealth.Add(25);
        target.ListenActionPoint(ActionPointType.PostReceiveDamage, rescue);
        Strike(world, attacker, target, 2000);
        Require(target.Alive && target.CurrentHealth.Value == 25 && attacker.Shield == 0, "Rescued target credited as kill");
        target.UnListenActionPoint(ActionPointType.PostReceiveDamage, rescue);
        Strike(world, attacker, target, 2000);
        Require(target.IsDisposed && attacker.Shield == 55, "Missing kill trigger");
    }

    private static void CheckPassiveOrder()
    {
        using var world = new BattleWorld(66);
        var source = PassiveUnit(world);
        var target = PassiveUnit(world);
        var sequence = new List<int>();
        var old = new List<int>();
        source.ListenActionPoint(ActionPointType.PostCauseDamage, _ => old.Add(1));
        source.ListenActionPoint(ActionPointType.PostCauseDamage, _ => old.Add(2));
        PassiveSpec Mark(int id, PassiveEvent trigger, int priority) => new PassiveSpec(id,
            SkillSpec.Passive(4200 + id, PassiveAim.Self, EffectSpec.ApplyBuff(10,
                new BuffDefinition { Id = id, Duration = 10 }, EffectRecipient.Caster)), trigger, priority: priority);
        var later = Mark(5, PassiveEvent.AfterDamageDealt, 30);
        target.Subscribe<StatusChanged>(e =>
        {
            sequence.Add(e.Id);
            if (e.Id != 2) return;
            world.UnbindPassive(source, later.Id);
            world.BindPassive(source, later);
        });
        source.Subscribe<StatusChanged>(e => sequence.Add(e.Id));
        world.BindPassive(source, later);
        world.BindPassive(source, Mark(3, PassiveEvent.AfterDamageDealt, 20));
        world.BindPassive(target, Mark(2, PassiveEvent.AfterDamageTaken, 20));
        world.BindPassive(source, Mark(4, PassiveEvent.AfterDamageDealt, 10));
        Strike(world, source, target, 1);
        Require(sequence.SequenceEqual(new[] { 4, 2, 3 }) && old.SequenceEqual(new[] { 2, 1 }),
            "Cross-owner priority, stale binding or legacy order");
        Strike(world, source, target, 1);
        Require(sequence.Last() == 5, "Rebound passive missing on next event");
    }

    private static void CheckCounters()
    {
        foreach (bool allow in new[] { false, true })
        {
            using var world = new BattleWorld(67);
            var a = PassiveUnit(world);
            var b = PassiveUnit(world);
            var retaliate = SkillSpec.Passive(4103, PassiveAim.EventSource, EffectSpec.Damage(10, 7));
            var counter = new PassiveSpec(5104, retaliate, PassiveEvent.AfterDamageTaken, allowTriggered: allow);
            world.BindPassive(a, counter);
            world.BindPassive(b, counter);
            Strike(world, a, b, 20);
            Require(a.CurrentHealth.Value == 1193 && b.CurrentHealth.Value == (allow ? 1173 : 1180) &&
                world.PassiveTriggers == (allow ? 2 : 1) && world.PassiveOverflows == 0, "Counter loop or filter");
        }
    }

    private static void CheckPassiveProbability()
    {
        using var world = new BattleWorld(68);
        using var control = new BattleWorld(68);
        var source = PassiveUnit(world);
        var target = PassiveUnit(world);
        var shield = SkillSpec.Passive(4104, PassiveAim.Self, EffectSpec.Shield(10, 1));
        world.BindPassive(source, new PassiveSpec(5105, shield, PassiveEvent.AfterDamageDealt, chanceBp: 0));
        world.BindPassive(source, new PassiveSpec(5106, shield, PassiveEvent.AfterDamageDealt));
        uint initial = world.PassiveRandomState;
        Strike(world, source, target, 1);
        Require(world.PassiveRandomState == initial && world.PassiveTriggers == 1, "Probability endpoints rolled");
        world.BindPassive(source, new PassiveSpec(5107, shield, PassiveEvent.AfterDamageDealt, chanceBp: 5000));
        for (int i = 0; i < 80; i++)
        {
            Strike(world, source, target, 1);
            Require(world.RollCritical(.5f) == control.RollCritical(.5f), "Passive RNG changed crit stream");
        }
        Require(world.PassiveTriggers > 81 && world.PassiveTriggers < 161, "Chance ignored");
    }

    private static void CheckPassiveBudget()
    {
        using var world = new BattleWorld(69);
        var source = PassiveUnit(world);
        var target = PassiveUnit(world);
        var shield = SkillSpec.Passive(4105, PassiveAim.Self, EffectSpec.Shield(10, 1));
        var errors = new List<string>();
        source.World.ErrorLog = e => errors.Add(e.Message);
        for (int i = 1; i <= BattleWorld.PassiveTriggerLimit + 1; i++)
            world.BindPassive(source, new PassiveSpec(i, shield, PassiveEvent.AfterDamageDealt));
        Strike(world, source, target, 1);
        Require(world.PassiveTriggers == BattleWorld.PassiveTriggerLimit && world.PassiveOverflows == 1 &&
            errors.Count == 1 && errors[0].Contains("root=1") && errors[0].Contains("binding=65"), "Budget or diagnostic");
        world.UnbindPassive(source, 65);
        Strike(world, source, target, 1);
        Require(world.PassiveTriggers == 2 * BattleWorld.PassiveTriggerLimit, "Budget leaked across roots");
    }

    private static void CheckPassiveDot()
    {
        using var world = new BattleWorld(70);
        var a = PassiveUnit(world);
        var b = PassiveUnit(world);
        var dot = new BuffDefinition { Id = 710, Duration = 3, Delay = 1, PeriodicDamage = 5, Interval = 1 };
        world.BindPassive(b, new PassiveSpec(5108, SkillSpec.Passive(4106, PassiveAim.EventSource,
            EffectSpec.ApplyBuff(10, dot)), PassiveEvent.AfterDamageTaken, allowTriggered: true));
        world.BindPassive(a, new PassiveSpec(5109, SkillSpec.Passive(4107, PassiveAim.Self,
            EffectSpec.Shield(10, 100)), PassiveEvent.AfterDamageTaken));
        Strike(world, a, b, 1);
        for (int i = 0; i < 8; i++) world.Step();
        Require(a.CurrentHealth.Value == 1185 && a.Shield == 0 && world.PassiveTriggers == 1,
            "Passive origin lost across a delayed periodic status");
    }

    private static void CheckPassiveLifetime()
    {
        var host = ECSNode.CreateIsolated(71);
        var owner = host.AddChild<BattleActor>();
        using (var world = new BattleWorld(71, host: host))
        {
            world.Attach(owner, Delivery(4010));
            var foe = PassiveUnit(world);
            var reaction = new PassiveSpec(5110, SkillSpec.Passive(4110, PassiveAim.Self,
                EffectSpec.Shield(10, 6)), PassiveEvent.AfterDamageTaken);
            world.BindPassive(foe, LowHealthShield());
            owner.ListenActionPoint(ActionPointType.PostReceiveDamage, _ => world.BindPassive(owner, reaction));
            Strike(world, foe, owner, 1);
            Require(owner.Shield == 0, "Binding was triggered by the event that installed it");
            Strike(world, foe, owner, 1);
            Require(owner.Shield == 6 && world.PassiveTriggers == 1, "Listener absent after install");
        }
        Require(!owner.IsDisposed && !owner.HasComponent<PassiveComponent>(), "Passive survived host detach");
        Entity.Destroy(host);
    }

    private static void CheckShieldSnapshot()
    {
        var primary = Delivery(4011);
        primary.Range = 100;
        primary.FixedDamage = 10;
        var enemy = primary;
        enemy.Id++;
        enemy.FixedDamage = 841;
        var setup = new BattleSetup
        {
            Mode = BattleMode.Duel, TickRate = 20, MaxTicks = 10, MaxEnemies = 1,
            Hero = new FighterSetup { Stats = new ActorStats { MaxHealth = 1200 }, Attack = primary, Radius = 5 }
        };
        setup.Hero.SetPassives(LowHealthShield());
        setup.Waves.Add(new WaveSetup
        {
            Count = 1, SpawnX = 50,
            Enemy = new FighterSetup { Stats = new ActorStats { MaxHealth = 1200 }, Attack = enemy, Radius = 5 }
        });
        using var duel = new OpeningDuel(72, setup);
        duel.Advance(.05);
        Require(duel.Hero.Health == 359 && duel.Hero.Shield == 240, "Duel shield snapshot missing");
        duel.Advance(.05);
        Require(duel.Hero.Health == 0 && duel.Hero.Shield == 0, "Dead fighter retained shield");
    }
}
