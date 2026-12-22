using EGamePlay.Combat;
using GameConfig;
using GameConfig.battle;
using GameLogic;
using Luban;

static partial class Checks
{
    public static void CheckEffects(bool checkCurrentTables = false)
    {
        CheckOrderedEffects();
        CheckDelivery();
        CheckFriendlyEffects();
        CheckDamageBasis();
        CheckInFlightDefinition();
        CheckInvalidEffects();
        if (checkCurrentTables) CheckMappedSkills();
        Console.WriteLine("Effects: order, damage references, targeting, delay, repeats, snapshots and validation passed");
    }

    private static void CheckMappedSkills()
    {
        var waves = StageRunner.Load(BattleConfigMapper.Waves);
        var duel = StageRunner.Load(BattleConfigMapper.Duel);
        var attacks = new[] { waves.Hero, duel.Hero }.Concat(waves.Waves.Concat(duel.Waves).Select(w => w.Enemy))
            .Select(unit => unit.AttackSpec).ToArray();
        var skills = attacks.Append(waves.ActiveSpec).OrderBy(s => s.Id).ToArray();
        Require(skills.Select(s => s.Id).SequenceEqual(new[] { 1001, 1002, 1003, 1004, 1101, 2001, 2002 }),
            "Skill fixture no longer covers the seven original skills");
        Require(skills.Sum(s => s.EffectCount) == 11 && skills.All(s => !s.Legacy),
            "All seven skills must use the eleven explicit effect rows");
        CheckIceBlast(skills.Single(s => s.Id == 1101));
        CheckIceBlast(SkillSpec.FromLegacy(new SkillDefinition
        {
            Id = 1101, AreaRadius = 165, HitDelayTicks = 1, CooldownTicks = 80,
            FixedDamage = 145, DisableCrit = true, LifeStealPercent = 15,
            Statuses = new[] { new BuffDefinition { Id = 3101, Duration = 30, Control = 6 } }
        }));
        Console.WriteLine("Ice blast (legacy and rows): A lost 20 shield + 105 HP, B=120, leech=36, freeze expired");
        foreach (var attack in attacks) CheckPrimarySkill(attack);
        CheckTableValidation();
        Console.WriteLine("Mapped effects: " + string.Join(", ", skills.Select(s => $"{s.Id} x{s.EffectCount}")));
    }

    // Pass modified binary rows through Luban's generated reader, including ResolveRef.
    private static void CheckTableValidation()
    {
        var tables = new Tables(name => new ByteBuf(File.ReadAllBytes(
            Path.Combine(AppContext.BaseDirectory, "Configs", name + ".bytes"))));
        var original = tables.TbBattleSkillEffect.DataList;
        using var baseline = new WaveBattle(20261215, BattleConfigMapper.Read(tables, BattleConfigMapper.Waves));
        var expected = baseline.CaptureReplay();
        BattleSetup Change(int id, int? skill = null, int? seq = null, int? from = null,
            int? buff = null, string? op = null, int? value = null, bool drop = false)
        {
            var buffer = new ByteBuf();
            var rows = original.Reverse().Where(r => !drop || r.SkillId != id).ToArray();
            buffer.WriteSize(rows.Length);
            foreach (var row in rows)
            {
                bool edit = row.Id == id;
                buffer.WriteInt(row.Id);
                buffer.WriteInt(edit ? skill ?? row.SkillId : row.SkillId);
                buffer.WriteInt(edit ? seq ?? row.Seq : row.Seq);
                buffer.WriteString(edit ? op ?? row.Op : row.Op);
                buffer.WriteString(row.Recipient);
                buffer.WriteString(row.Basis);
                buffer.WriteInt(edit ? value ?? row.Value : row.Value);
                buffer.WriteInt(row.RatioBp);
                buffer.WriteBool(row.Crit);
                buffer.WriteInt(edit ? buff ?? row.BuffId : row.BuffId);
                buffer.WriteInt(edit ? from ?? row.FromSeq : row.FromSeq);
                buffer.WriteString(row.DispelType);
            }
            tables.TbBattleSkillEffect = new TbBattleSkillEffect(buffer);
            return BattleConfigMapper.Read(tables, BattleConfigMapper.Waves);
        }

        static void Reject(Func<BattleSetup> load, string field)
        {
            try { load(); }
            catch (InvalidDataException e) when (e.Message.Contains(field)) { return; }
            throw new InvalidOperationException($"Expected a configuration error for {field}");
        }

        Reject(() => Change(110101, skill: 999999), "skill_id");
        Reject(() => Change(1001, drop: true), "no SkillEffect");
        Reject(() => Change(1101, drop: true), "no SkillEffect");
        Reject(() => Change(110102, seq: 10), ".seq");
        Reject(() => Change(110102, from: 30), "from_seq");
        Reject(() => Change(110103, buff: 999999), "buff_id");
        Reject(() => Change(110101, op: "Unsupported"), "op=");
        var mapped = Change(110101, value: 123);
        Require(mapped.ActiveSpec[0].Value == 123 && mapped.ActiveSpec[1].FromSequence == 10,
            "Changed or reversed rows did not reach the ordered spec");
        using var battle = new WaveBattle(20261215, mapped);
        int before = battle.Monster.Health;
        Require(battle.RequestBlast(), "Table-driven blast rejected");
        battle.Advance(1d / mapped.TickRate);
        Require(battle.Monster.Health == before - 123, "Changed effect did not reach the active skill slot");
        // Restore a Legacy attack in a separate fixture to exercise both sides of migration.
        var skills = new ByteBuf();
        skills.WriteSize(tables.TbBattleSkill.DataList.Count);
        foreach (var row in tables.TbBattleSkill.DataList)
        {
            skills.WriteInt(row.Id);
            skills.WriteString(row.Name);
            skills.WriteInt(row.Delay);
            skills.WriteInt(row.Cooldown);
            skills.WriteInt(row.Damage);
            skills.WriteInt(row.Reach);
            skills.WriteInt(row.Area);
            skills.WriteInt(row.Steal);
            skills.WriteBool(row.NoCrit);
            skills.WriteInt(row.Bonus);
            skills.WriteInt(row.BonusTicks);
            skills.WriteInt(row.BuffId);
            skills.WriteString(row.Id == 1001 ? "Legacy" : row.EffectMode);
            skills.WriteString(row.Kind);
            skills.WriteString(row.Aim);
        }
        tables.TbBattleSkill = new TbBattleSkill(skills);
        Reject(() => Change(110101), "Legacy");
        var mixed = Change(1001, drop: true);
        Require(mixed.Hero.AttackSpec.Legacy && !mixed.ActiveSpec.Legacy, "Mixed source compatibility");
        using var mixedBattle = new WaveBattle(20261215, mixed);
        var actual = mixedBattle.CaptureReplay();
        Require(actual.ConfigId == expected.ConfigId && actual.RulesVersion == expected.RulesVersion,
            "Legacy migration changed the effective fingerprint");
        Console.WriteLine($"Table effects: 8 invalid inputs rejected, reversed rows dealt 123 HP, mixed v{actual.RulesVersion} matched");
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

    private static void CheckPrimarySkill(SkillSpec attack)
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
        int damage = attack.Id switch
        {
            1001 or 2001 => 50,
            1002 => 46,
            1003 => 52,
            1004 => 58,
            2002 => 82,
            _ => throw new InvalidOperationException($"Missing primary fixture {attack.Id}")
        };
        var basis = attack.Id is 1001 or 2001 ? ValueBasis.BasicAttack : ValueBasis.Flat;
        Require(attack[0].Basis == basis && attack[0].CanCrit, $"Attack basis or crit flag for {attack.Id}");
        Require(victim.CurrentHealth.Value == 500 - damage, $"Attack formula for {attack.Id}");
        if (attack.Id != 2001) return;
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
