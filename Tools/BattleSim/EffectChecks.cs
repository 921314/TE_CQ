using EGamePlay.Combat;

static partial class Checks
{
    public static void CheckEffects()
    {
        CheckOrderedEffects();
        CheckDelivery();
        CheckFriendlyEffects();
        CheckDamageBasis();
        CheckInFlightDefinition();
        CheckInvalidEffects();
        var delivery = Delivery(1101);
        delivery.AreaRadius = 165;
        delivery.CooldownTicks = 80;
        CheckIceBlast(SkillSpec.Compose(delivery, false, EffectSpec.Damage(10, 145),
            EffectSpec.LifeSteal(20, 10, 1500),
            EffectSpec.ApplyBuff(30, new BuffDefinition { Id = 3101, Duration = 30, Control = 6 })));
        CheckIceBlast(SkillSpec.FromLegacy(new SkillDefinition
        {
            Id = 1101, AreaRadius = 165, HitDelayTicks = 1, CooldownTicks = 80,
            FixedDamage = 145, DisableCrit = true, LifeStealPercent = 15,
            Statuses = new[] { new BuffDefinition { Id = 3101, Duration = 30, Control = 6 } }
        }));
        Console.WriteLine("Ice blast (legacy and rows): A lost 20 shield + 105 HP, B=120, leech=36, freeze expired");
        CheckDrain(SkillSpec.Compose(Delivery(2001), false, EffectSpec.BasicAttack(10),
            EffectSpec.LifeSteal(20, 10, 1000),
            EffectSpec.ApplyBuff(30, new BuffDefinition { Id = 2001, Duration = 25 }, EffectRecipient.Caster, 15)));
        Console.WriteLine("Effects: order, damage references, targeting, delay, repeats, snapshots and validation passed");
    }

    private static void CheckIceBlast(SkillSpec blast)
    {
        using var world = new BattleWorld(1, captureViews: true);
        var caster = world.SpawnWithSkill(new ActorStats { MaxHealth = 1000 }, blast);
        var a = world.SpawnWithSkill(new ActorStats { MaxHealth = 105 }, blast);
        var b = world.SpawnWithSkill(new ActorStats { MaxHealth = 265 }, blast);
        caster.SetTeam(1);
        a.SetTeam(2);
        b.SetTeam(2);
        caster.CurrentHealth.Minus(200);
        a.Shield = 20;
        world.Space.Place(caster, new BattlePoint(-200, 0));
        world.Space.Place(a, default, 10);
        world.Space.Place(b, new BattlePoint(175, 0), 10);
        world.Views.Clear();
        Require(world.TryCastAtSpec(caster, default, blast), "Ice blast rejected");
        world.Step();
        var healing = Enumerable.Range(0, world.Views.Count).Select(i => world.Views[i]).Single(v => v.ActorId == caster.Id);
        Require(a.IsDisposed && a.Shield == 0 && b.CurrentHealth.Value == 120 &&
            b.ControlMask == 6 && b.GetComponent<CombatStatuses>().Contains(3101), "Ice blast targets or control");
        Require(caster.CurrentHealth.Value == 836 && healing.Healing == 36,
            "Life steal must floor 105 * 15% and 145 * 15% separately, excluding shield and overkill");
        for (int i = 0; i < 29; i++) world.Step();
        Require(b.ControlMask == 6, "Freeze ended before 30 ticks");
        world.Step();
        Require(b.ControlMask == 0 && !b.GetComponent<CombatStatuses>().Contains(3101), "Freeze expiration");
    }

    private static void CheckDrain(SkillSpec attack)
    {
        using var world = new BattleWorld(12);
        // 200 attack against 600 defense still deals 50. A flat +15 now differs from +15%.
        var stats = new ActorStats { MaxHealth = 500, Attack = 200, Defense = 600 };
        var source = world.SpawnWithSkill(stats, attack);
        var victim = world.SpawnWithSkill(stats, attack);
        source.SetTeam(1);
        victim.SetTeam(2);
        source.CurrentHealth.Minus(100);
        Require(world.TryCast(source, victim), "Primary cast rejected");
        for (int i = 0; i < attack.HitDelayTicks; i++) world.Step();
        Require(victim.CurrentHealth.Value == 450, "Drain attack formula");
        Require(source.CurrentHealth.Value == 405 && source.Attributes.Attack.Value == 215,
            "Drain must buff the caster after damage");
        for (int i = 0; i < 24; i++) world.Step();
        Require(source.Attributes.Attack.Value == 215, "Drain attack modifier ended early");
        world.Step();
        Require(source.Attributes.Attack.Value == 200, "Drain attack modifier expiration");
    }

    private static SkillDefinition Delivery(int id) =>
        new SkillDefinition { Id = id, HitDelayTicks = 1, CooldownTicks = 1 };

    private static void CheckOrderedEffects()
    {
        var rows = new[]
        {
            EffectSpec.LifeSteal(40, 10, 5000), EffectSpec.Damage(20, 40), EffectSpec.Damage(10, 20),
            EffectSpec.LifeSteal(30, 20, 2500), EffectSpec.MaxHealthShield(50, 2000)
        };
        var spec = SkillSpec.Compose(Delivery(7101), false, rows);
        Require(rows[0].Sequence == 40 && spec[0].Sequence == 10, "Composition must sort a private copy");
        rows[2] = EffectSpec.Damage(10, 90);
        using var world = new BattleWorld(2);
        var stats = new ActorStats { MaxHealth = 100 };
        var caster = world.SpawnWithSkill(stats, spec);
        var victim = world.SpawnWithSkill(stats, spec);
        caster.CurrentHealth.Minus(50);
        victim.Shield = 10;
        Require(world.TryCast(caster, victim), "Composed primary rejected");
        world.Step();
        Require(victim.CurrentHealth.Value == 50 && caster.CurrentHealth.Value == 65 && caster.Shield == 20,
            "Each leech must use its own source damage after shield absorption");
        victim.CurrentHealth.Minus(40);
        Require(world.TryCastSpec(caster, victim, spec), "Composed recast rejected");
        world.Step();
        Require(victim.IsDisposed && caster.CurrentHealth.Value == 70,
            "A skipped second hit must yield zero without losing the first lethal hit");
    }

    private static void CheckFriendlyEffects()
    {
        using var world = new BattleWorld(3);
        var aid = SkillSpec.Compose(Delivery(7102), true, EffectSpec.Heal(10, 30), EffectSpec.Shield(20, 12));
        var stats = new ActorStats { MaxHealth = 100 };
        var source = world.SpawnWithSkill(stats, aid);
        var ally = world.SpawnWithSkill(stats, aid);
        var enemy = world.SpawnWithSkill(stats, aid);
        source.SetTeam(1);
        ally.SetTeam(1);
        enemy.SetTeam(2);
        ally.CurrentHealth.Minus(5);
        ally.Shield = 15;
        Require(!world.TryCast(source, enemy) && !world.TryCastAtSpec(source, default, aid) &&
            world.TryCast(source, ally), "Friendly effects must select a friendly unit");
        world.Step();
        Require(ally.CurrentHealth.Value == 100 && ally.Shield == 15, "Healing cap or stronger shield");
        Require(world.TryCast(source, source), "Self cast rejected");
        world.Step();
        Require(source.Shield == 12, "Self shield missing");
    }

    private static void CheckDamageBasis()
    {
        using var world = new BattleWorld(4);
        var skill = SkillSpec.Compose(Delivery(7103), false, EffectSpec.BasicAttack(10),
            EffectSpec.Damage(20, 0), EffectSpec.Damage(30, 5, 1250));
        var stats = new ActorStats { MaxHealth = 100, Attack = 100, Defense = 100 };
        var source = world.SpawnWithSkill(stats, skill);
        var victim = world.SpawnWithSkill(stats, skill);
        Require(world.TryCast(source, victim), "Damage cast rejected");
        world.Step();
        Require(victim.CurrentHealth.Value == 32, "Expected 50 basic, 0 flat and ceil(5 + 12.5) scaled damage");
    }

    private static void CheckDelivery()
    {
        var delivery = Delivery(7104);
        delivery.Repeats = 2;
        delivery.RepeatDelay = 2;
        var buff = new BuffDefinition { Id = 9104, Delay = 2, Duration = 3, Control = 2 };
        var earlier = buff;
        earlier.Control = 4;
        var skill = SkillSpec.Compose(delivery, false, EffectSpec.Damage(10, 10),
            EffectSpec.ApplyBuff(30, buff), EffectSpec.ApplyBuff(20, earlier));
        var stats = new ActorStats { MaxHealth = 100 };
        using var world = new BattleWorld(5);
        var source = world.SpawnWithSkill(stats, skill);
        var victim = world.SpawnWithSkill(stats, skill);
        Require(world.TryCast(source, victim), "Repeat cast rejected");
        for (int tick = 1; tick <= 12; tick++)
        {
            world.Step();
            int hits = Math.Min(3, (tick + 1) / 2);
            Require(victim.CurrentHealth.Value == 100 - 10 * hits, $"Repeat count at tick {tick}");
            Require(victim.ControlMask == (tick >= 3 && tick < 10 ? 2 : 0), $"Delayed refresh at tick {tick}");
        }
        Require(world.TryCast(source, victim), "Repeat recast rejected");
        world.Step();
        source.CurrentHealth.SetDie();
        for (int i = 0; i < 5; i++) world.Step();
        Require(victim.CurrentHealth.Value == 60 && victim.ControlMask == 0, "Delayed effects survived caster death");

        var legacy = Delivery(7106);
        legacy.Statuses = new[] { earlier, buff };
        var next = world.Spawn(stats, legacy);
        Require(world.TryCast(next, victim), "Legacy delayed cast rejected");
        for (int i = 0; i < 3; i++) world.Step();
        Require(victim.ControlMask == 4, "Legacy same-tick delays changed their original reverse ordering");
    }

    private static void CheckInvalidEffects()
    {
        static void Reject(Action compose)
        {
            try { compose(); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Invalid effect rows accepted");
        }

        var delivery = Delivery(7105);
        var hit = EffectSpec.Damage(10, 1);
        Reject(() => SkillSpec.Compose(delivery, false));
        Reject(() => SkillSpec.Compose(delivery, false, hit, hit));
        Reject(() => SkillSpec.Compose(delivery, false, hit, EffectSpec.LifeSteal(20, 5, 1000)));
        Reject(() => SkillSpec.Compose(delivery, false, hit, EffectSpec.LifeSteal(5, 10, 1000)));
        Reject(() => SkillSpec.Compose(delivery, false, hit, EffectSpec.MaxHealthShield(20, 500),
            EffectSpec.LifeSteal(30, 20, 1000)));
        Reject(() => SkillSpec.Compose(delivery, true, hit));
        Reject(() => SkillSpec.Compose(delivery, false, EffectSpec.Heal(10, 1)));
        Reject(() => EffectSpec.ApplyBuff(10, new BuffDefinition { Id = 1 }));
        Reject(() => EffectSpec.Damage(10, 1, -1));
        Reject(() => EffectSpec.ApplyBuff(10, new BuffDefinition { Id = 1, Duration = 1, AttackPercent = 10 },
            flatAttack: 1));
        delivery.FixedDamage = 1;
        Reject(() => SkillSpec.Compose(delivery, false, hit));
    }

    private static void CheckInFlightDefinition()
    {
        using var world = new BattleWorld(7);
        var projectile = new SkillDefinition
        {
            Id = 1001, FixedDamage = 10, HitDelayTicks = 1, CooldownTicks = 1,
            ProjectileSpeed = 50, Statuses = new[] { new BuffDefinition { Id = 20, Duration = 12, Control = 2 } }
        };
        var original = world.PrepareSkill(projectile);
        var copy = projectile;
        copy.Statuses = projectile.Statuses.ToArray();
        using var other = new BattleWorld(7);
        Require(ReferenceEquals(original, world.PrepareSkill(copy)) &&
            !ReferenceEquals(original, other.PrepareSkill(copy)), "Skill sharing must be local to a battle");
        var stats = new ActorStats { MaxHealth = 100 };
        var source = world.Spawn(stats, projectile);
        var victim = world.Spawn(stats, projectile);
        source.SetTeam(1);
        victim.SetTeam(2);
        world.Space.Place(source, default, 5);
        world.Space.Place(victim, new BattlePoint(150, 0), 5);
        Require(world.TryCast(source, victim), "Launch first variant");
        projectile.Statuses[0].Control = 4;
        world.Step();
        projectile.Statuses[0] = new BuffDefinition { Id = 21, Duration = 6, Control = 4 };
        Require(!ReferenceEquals(original, world.PrepareSkill(projectile)), "Status-only variant ignored");
        projectile.FixedDamage = 17;
        Require(world.TryCast(source, victim, projectile), "Launch second variant");
        world.Step();
        world.Step();
        Require(victim.CurrentHealth.Value == 90 && victim.ControlMask == 2,
            "Changing a same-ID definition modified an in-flight projectile");
        world.Step();
        Require(victim.CurrentHealth.Value == 73 && victim.ControlMask == 6,
            "Same-ID variant reused stale damage or status");
    }
}
