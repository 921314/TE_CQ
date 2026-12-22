using System;
using System.Collections.Generic;
using System.Linq;
using EGamePlay.Combat;

static partial class Checks
{
    public static void CheckBuffs()
    {
        CheckStatus();
        CheckBuffLifetime();
        CheckIntervalChange();
        CheckBuffReentry();
        CheckStackLimit();
        CheckSourceAndDispelOrder();
        CheckReplaceAndImmunity();
        CheckPulseDispel();
        CheckStatusValidation();
        CheckStackedCatalog();
        Console.WriteLine("Buffs: refresh, replace, stacks, sources, final pulse, dispel order, immunity and reentry passed");
    }

    private static BattleActor BuffUnit(BattleWorld world) =>
        world.Spawn(new ActorStats { MaxHealth = 1000, Attack = 100 }, Delivery(9010));

    private static void CastStatus(BattleWorld world, BattleActor caster, BattleActor target, params EffectSpec[] effects)
    {
        var skill = SkillSpec.Compose(Delivery(9011), false, effects);
        Require(world.TryCastSpec(caster, target, skill), "Status cast rejected");
        world.Step();
    }

    private static void CheckBuffLifetime()
    {
        using var world = new BattleWorld(63);
        var first = BuffUnit(world);
        var second = BuffUnit(world);
        var target = BuffUnit(world);
        var dot = new BuffDefinition { Id = 81, Duration = 4, Control = 2, PeriodicDamage = 5, Interval = 2 };
        var freeze = new BuffDefinition { Id = 82, Duration = 2, Control = 6, SpeedPercent = -50 };
        CastStatus(world, first, target, EffectSpec.ApplyBuff(10, dot), EffectSpec.ApplyBuff(20, freeze));
        Require(target.ControlMask == 6 && target.Attributes.MoveSpeed.Value == .5f, "Control overlap");
        dot.Duration = 3;
        CastStatus(world, second, target, EffectSpec.ApplyBuff(10, dot));
        first.CurrentHealth.SetDie();
        world.Step();
        Require(target.CurrentHealth.Value == 995 && target.ControlMask == 2 &&
            target.Attributes.MoveSpeed.Value == 1, "Refresh reset pulse, source or surviving control");
        world.Step();
        world.Step();
        var statuses = target.GetComponent<CombatStatuses>();
        Require(target.CurrentHealth.Value == 990 && statuses.Count == 0 && target.ControlMask == 0,
            "Expected a final pulse at expiry");
        CastStatus(world, second, target, EffectSpec.ApplyBuff(10, dot));
        second.CurrentHealth.SetDie();
        for (int i = 0; i < 3; i++) world.Step();
        Require(target.CurrentHealth.Value == 990 && statuses.Count == 0, "Expired source still pulsed");
    }

    private static void CheckBuffReentry()
    {
        using var world = new BattleWorld(64);
        var caster = BuffUnit(world);
        var target = BuffUnit(world);
        bool detached = false;
        target.Subscribe<AttributeUpdateEvent>(change =>
        {
            if (change.Numeric != target.Attributes.Attack || detached) return;
            detached = true;
            target.RemoveComponent<CombatStatuses>();
        });
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, new BuffDefinition
        {
            Id = 83, Duration = 10, Control = 6, AttackPercent = 50, SpeedPercent = -40, DamagePercent = 15
        }));
        Require(detached && !target.HasComponent<CombatStatuses>() && target.ControlMask == 0 &&
            target.Attributes.Attack.Value == 100 && target.Attributes.MoveSpeed.Value == 1 &&
            target.Attributes.CauseDamage.Value == 1, "Removed status left live modifiers in an attribute callback");
    }

    private static void CheckIntervalChange()
    {
        using var world = new BattleWorld(70);
        var caster = BuffUnit(world);
        var target = BuffUnit(world);
        var data = new BuffDefinition { Id = 97, Duration = 6, PeriodicDamage = 8, Interval = 3 };
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, data));
        data.Interval = 4;
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, data));
        for (int i = 0; i < 3; i++) world.Step();
        Require(target.CurrentHealth.Value == 1000, "Interval change kept the previous pulse tick");
        world.Step();
        Require(target.CurrentHealth.Value == 992, "New interval did not start at refresh");
    }

    private static void CheckStackLimit()
    {
        using var world = new BattleWorld(65);
        var caster = BuffUnit(world);
        var target = BuffUnit(world);
        var data = new BuffDefinition
        {
            Id = 84, Duration = 4, StackPolicy = BuffStackPolicy.Stack, MaxStacks = 2,
            SpeedPercent = -10, DamagePercent = 25, PeriodicDamage = 7, Interval = 2
        };
        var row = EffectSpec.ApplyBuff(10, data, flatAttack: 15);
        var changes = new List<StatusChanged>();
        target.Subscribe<StatusChanged>(changes.Add);
        for (int i = 0; i < 3; i++) CastStatus(world, caster, target, row);
        var statuses = target.GetComponent<CombatStatuses>();
        Require(statuses.Count == 1 && statuses.Stacks(84) == 2 && target.CurrentHealth.Value == 986 &&
            target.Attributes.Attack.Value == 130 && target.Attributes.MoveSpeed.Value == .8f &&
            target.Attributes.CauseDamage.Value == 1.5f, "Stacked attributes or periodic damage");
        for (int i = 0; i < 3; i++) world.Step();
        Require(statuses.Stacks(84) == 2, "Capped stacks failed to extend expiry");
        world.Step();
        Require(statuses.Count == 0 && target.CurrentHealth.Value == 958 && target.Attributes.Attack.Value == 100 &&
            target.Attributes.MoveSpeed.Value == 1 && target.Attributes.CauseDamage.Value == 1,
            "Stacked status cleanup or last pulse");
        Require(changes.Select(c => c.Stacks).SequenceEqual(new[] { 1, 2, 0 }) &&
            changes.All(c => c.InstanceId == changes[0].InstanceId) && changes[2].Removed, "Stack notifications");
    }

    private static void CheckSourceAndDispelOrder()
    {
        using var world = new BattleWorld(66);
        var first = BuffUnit(world);
        var second = BuffUnit(world);
        var target = BuffUnit(world);
        var data = new BuffDefinition
        {
            Id = 90, Duration = 20, SourceScope = BuffSourceScope.PerSource, DispelType = DispelType.Debuff,
            AttackPercent = -10, Control = 2
        };
        var row = EffectSpec.ApplyBuff(10, data);
        var skill = SkillSpec.Compose(Delivery(9011), false, row);
        var removals = new List<StatusChanged>();
        target.Subscribe<StatusChanged>(change => { if (change.Removed) removals.Add(change); });
        Require(world.TryCastSpec(first, target, skill) && world.TryCastSpec(second, target, skill),
            "Simultaneous independent sources");
        world.Step();
        var statuses = target.GetComponent<CombatStatuses>();
        Require(statuses.Count == 2 && statuses.Stacks(90, first.Id) == 1 &&
            statuses.Stacks(90, second.Id) == 1 && target.Attributes.Attack.Value == 80, "Per-source modifiers");
        data.Id = 91;
        data.AttackPercent = 0;
        data.Control = 4;
        var later = EffectSpec.ApplyBuff(10, data);
        data.Id = 89;
        var earlier = EffectSpec.ApplyBuff(20, data);
        data.Id = 88;
        data.DispelType = DispelType.None;
        data.Control = 0;
        CastStatus(world, first, target, later, earlier, EffectSpec.ApplyBuff(30, data));
        CastStatus(world, second, target, EffectSpec.Dispel(10, DispelType.Debuff, 1));
        Require(removals.Count == 1 && removals[0].SourceId == first.Id && statuses.Stacks(90) == 1 &&
            target.ControlMask == 6 && target.Attributes.Attack.Value == 90, "Source order or count-limited dispel");
        Require(statuses.Dispel(DispelType.Debuff) == 3 && statuses.Count == 1 && statuses.Contains(88) &&
            target.ControlMask == 0 && target.Attributes.Attack.Value == 100 &&
            removals.Select(c => c.Id).SequenceEqual(new[] { 90, 90, 89, 91 }), "Stable dispel or protected status");
    }

    private static void CheckReplaceAndImmunity()
    {
        using var world = new BattleWorld(67);
        var caster = BuffUnit(world);
        var target = BuffUnit(world);
        var control = new BuffDefinition
        {
            Id = 92, Duration = 5, Delay = 2, Control = 6, Tags = BuffTag.Control, DispelType = DispelType.Debuff
        };
        var ward = new BuffDefinition
        {
            Id = 93, Duration = 8, StackPolicy = BuffStackPolicy.Replace, ImmuneTags = BuffTag.Control,
            AttackPercent = 20, DispelType = DispelType.Buff
        };
        var changes = new List<StatusChanged>();
        target.Subscribe<StatusChanged>(changes.Add);
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, control));
        Require(!target.HasComponent<CombatStatuses>(), "Delayed effect allocated a status prematurely");
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, ward));
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, ward));
        var statuses = target.GetComponent<CombatStatuses>();
        Require(changes.Count == 3 && changes[1].Removed && changes[0].InstanceId != changes[2].InstanceId &&
            target.Attributes.Attack.Value == 120 && statuses.Count == 1 && !statuses.Contains(92),
            "Replace must rebuild the instance, and immunity is checked on delivery");
        control.Delay = 0;
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, control),
            EffectSpec.Dispel(20, DispelType.Buff), EffectSpec.ApplyBuff(30, control));
        Require(changes.Count == 5 && statuses.ImmuneTags == BuffTag.None && statuses.Contains(92) &&
            target.ControlMask == 6 && target.Attributes.Attack.Value == 100, "Dispel and reapply in one chain");
        CastStatus(world, caster, target, EffectSpec.ApplyBuff(10, control, EffectRecipient.Caster),
            EffectSpec.Dispel(20, DispelType.Debuff, recipient: EffectRecipient.Caster));
        Require(caster.ControlMask == 0 && target.ControlMask == 6, "Caster dispel affected the opponent");
    }

    private static void CheckPulseDispel()
    {
        using var world = new BattleWorld(68);
        var source = BuffUnit(world);
        var target = BuffUnit(world);
        var pulse = new BuffDefinition
        {
            Id = 94, Duration = 4, Interval = 1, PeriodicDamage = 10, DispelType = DispelType.Debuff
        };
        var one = EffectSpec.ApplyBuff(10, pulse);
        pulse.Id = 95;
        var two = EffectSpec.ApplyBuff(20, pulse);
        CastStatus(world, source, target, one, two);
        var statuses = target.GetComponent<CombatStatuses>();
        bool nested = false;
        target.Subscribe<StatusChanged>(change =>
        {
            if (!change.Removed || nested) return;
            nested = world.TryCastSpec(source, target, SkillSpec.Compose(Delivery(9012), false, one));
            source.GetComponent<TimedSkillComponent>().Update();
        });
        int removed = 0;
        target.ListenActionPoint(ActionPointType.PostReceiveDamage, _ => removed += statuses.Dispel(DispelType.Debuff));
        world.Step();
        Require(nested && removed == 2 && target.CurrentHealth.Value == 990 && statuses.Count == 1 && statuses.Contains(94),
            "Nested dispel consumed a new instance or dispatched a removed pulse");
        world.Step();
        Require(target.CurrentHealth.Value == 980 && statuses.Count == 0 && removed == 3, "Nested status pulse timing");
    }

    private static void CheckStatusValidation()
    {
        static void Reject(Action build)
        {
            try { build(); }
            catch (ArgumentException) { return; }
            throw new InvalidOperationException("Invalid status parameters accepted");
        }
        var data = new BuffDefinition { Id = 96, Duration = 1, StackPolicy = BuffStackPolicy.Stack };
        Reject(() => EffectSpec.ApplyBuff(10, data));
        data.MaxStacks = 3;
        data.StackPolicy = BuffStackPolicy.Refresh;
        Reject(() => EffectSpec.ApplyBuff(10, data));
        data.MaxStacks = 1;
        data.Tags = (BuffTag)8;
        Reject(() => EffectSpec.ApplyBuff(10, data));
        Reject(() => EffectSpec.Dispel(10, DispelType.None));
        Reject(() => EffectSpec.Dispel(10, DispelType.Buff, -1));
        using var world = new BattleWorld(69);
        var delivery = Delivery(9013);
        data.Tags = BuffTag.Control;
        delivery.Statuses = new[] { data };
        var cached = world.PrepareSkill(delivery);
        delivery.Statuses[0].ImmuneTags = BuffTag.Attribute;
        Require(!ReferenceEquals(cached, world.PrepareSkill(delivery)), "Status immunity missing from skill cache key");
    }

    private static void CheckStackedCatalog()
    {
        var attack = Delivery(9014);
        attack.Repeats = 2;
        attack.RepeatDelay = 1;
        attack.FixedDamage = 1;
        attack.Statuses = new[]
        {
            new BuffDefinition { Id = 98, Duration = 6, StackPolicy = BuffStackPolicy.Stack, MaxStacks = 3 }
        };
        var catalog = new SkillCatalog { TicksPerSecond = 20, Skills = new[] { attack } };
        Require(catalog.Verify().EndsWith("/1"), "Catalog counted extra layers as separate instances");
    }
}
