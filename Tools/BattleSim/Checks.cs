using EGamePlay;
using EGamePlay.Combat;
using GameLogic;

static partial class Checks
{
    static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void Run()
    {
        CheckMechanics();
        CheckReplayMatrix();
        CheckOpeningDuel(StageRunner.Load(BattleConfigMapper.Duel));
        CheckConfiguredWaves(StageRunner.Load(BattleConfigMapper.Waves));
        Console.WriteLine("Core checks passed");
    }

    public static void CheckMechanics()
    {
        CheckOwnership();
        CheckSettlement();
        CheckEffects();
        CheckNumericAndViews();
        CheckSessions();
        CheckReplayRules();
        var logic = typeof(BattleWorld).Assembly;
        Require(typeof(ECSNode).Assembly == logic, "EC and rules must use the shared battle sources");
        Require(logic.GetReferencedAssemblies().All(a => a.Name == "netstandard" ||
            a.Name!.StartsWith("System", StringComparison.Ordinal)), "Unexpected dependency in battle logic");
        var module = new BattleModule();
        var stats = new ActorStats { MaxHealth = 100, Attack = 40, Defense = 40 };
        var skill = new SkillDefinition { Id = 1, HitDelayTicks = 2, CooldownTicks = 4, LifeStealPercent = 50,
            AttackBonus = 10, BuffTicks = 2 };
        using var first = module.CreateWorld(123, 20, false);
        using var second = new BattleWorld(123);
        var a = first.Spawn(stats, skill);
        var b = first.Spawn(stats, skill);
        var c = second.Spawn(stats, skill);
        Require(ECSNode.Instance == null && a.World != c.World && !first.TryCast(a, c), "World isolation");
        a.CurrentHealth.Minus(5);
        int deaths = 0;
        first.ActorDied += actor => { Require(actor == b, "Death target"); deaths++; };
        var order = new List<string>();
        a.ListenActionPoint(ActionPointType.PreCauseDamage, _ => order.Add("attack"));
        b.ListenActionPoint(ActionPointType.PreReceiveDamage, _ => order.Add("defend"));
        a.ListenActionPoint(ActionPointType.PostCauseDamage, _ => order.Add("hit"));
        b.ListenActionPoint(ActionPointType.PostReceiveDamage, _ => order.Add("hurt"));
        Require(first.TryCast(a, b), "Initial cast");
        first.Step();
        Require(b.CurrentHealth.Value == 100 && order.Count == 0, "Windup");
        first.Step();
        Require(string.Join(",", order) == "attack,defend,hit,hurt", "Action order");
        Require(a.CurrentHealth.Value == 100 && b.CurrentHealth.Value == 80, "Damage and healing limit");
        Require(a.Attributes.Attack.Value == 50 && !first.TryCast(a, b), "Modifier and cooldown");
        first.Step();
        first.Step();
        Require(a.Attributes.Attack.Value == 40 && first.TryCast(a, b), "Modifier expiry and recast");
        b.CurrentHealth.Minus(78);
        first.Step();
        first.Step();
        Require(deaths == 1 && b.CurrentHealth.Value == 0 && !first.TryCast(b, a), "Death lifecycle");
        Require(c.CurrentHealth.Value == 100 && second.TickNumber == 0, "Independent clocks");
        first.Dispose();
        Require(a.IsDisposed && a.World.AllComponents.Count == 0 && !c.IsDisposed, "World cleanup");
        CheckPlayback(stats, skill);
        CheckTeamPlayback(stats, skill);
        CheckLifecycle();
        CheckWavesAndPassives();
        CheckHits();
        CheckBuffs();
        CheckPassives();
        CheckMoveAndCast();
        CheckMovementAndInterrupt();
        Console.WriteLine("Mechanics passed");
    }

    private static void CheckOpeningDuel(BattleSetup setup)
    {
        (long Tick, int Hero, int Monster, DuelResult Result)? expected = null;
        foreach (int speed in new[] { 1, 2, 4, 8 })
        {
            using var duel = new OpeningDuel(20261215, setup);
            duel.Speed = 0;
            Require(!duel.Advance(1) && duel.Tick == 0, "Paused opening duel advanced");
            duel.Speed = speed;
            while (duel.Result == DuelResult.Playing) duel.Advance(1.0 / setup.TickRate);
            Require(duel.Result == DuelResult.Draw ? duel.Tick == setup.MaxTicks :
                duel.Hero.Health == 0 || duel.Monster.Health == 0, "Final duel snapshot mismatch");
            var result = (duel.Tick, duel.Hero.Health, duel.Monster.Health, duel.Result);
            expected ??= result;
            Require(result == expected && !duel.Advance(1), "Opening duel replay mismatch");
        }
        Console.WriteLine($"Opening duel {expected} at 1/2/4/8x");
    }

    public static void CheckWaveBattle()
    {
        CheckMoveAndCast();
        CheckMovementAndInterrupt();
        CheckConfiguredWaves(StageRunner.Load(BattleConfigMapper.Waves));
    }

    private static void CheckConfiguredWaves(BattleSetup setup)
    {
        using (var timeout = new WaveBattle(1, setup, maxTicks: 1))
        {
            timeout.Advance(1.0 / setup.TickRate);
            Require(timeout.Tick == 1 && timeout.Result != DuelResult.Playing, "Timeout settlement");
        }

        (long Tick, int Kills, int Wave, int Health, DuelResult Result)? expectedIdle = null;
        foreach (int speed in new[] { 1, 2, 4, 8 })
        {
            using var idle = new WaveBattle(20261215, setup) { Speed = speed };
            for (int frame = 0; idle.Result == DuelResult.Playing; frame++)
                idle.Advance(frame % 2 == 0 ? 0.012 : 0.073);
            var outcome = (idle.Tick, idle.Kills, idle.Wave, idle.Hero.Health, idle.Result);
            Console.WriteLine($"No input {speed}x {outcome}");
            expectedIdle ??= outcome;
            Require(outcome == expectedIdle && (idle.Result != DuelResult.Defeat || idle.Hero.Health == 0),
                "Defeat or batched speed mismatch");
        }

        (long Tick, int Health, int Kills, int Casts, DuelResult Result)? expected = null;
        foreach (int speed in new[] { 1, 2, 4, 8 })
        {
            using var battle = new WaveBattle(20261215, setup);
            battle.Speed = speed;
            int gaps = 0;
            while (battle.Result == DuelResult.Playing)
            {
                if (battle.CanCast) battle.RequestBlast();
                battle.Advance(1.0 / ((double)setup.TickRate * speed));
                if (battle.Result != DuelResult.Playing ||
                    battle.WaveWaitTicks != Math.Max(1, setup.Waves[battle.Wave - 1].GapTicks)) continue;
                Require(battle.LivingEnemies == 0 && !battle.RequestBlast(), "Wave gap incorrectly settled");
                gaps++;
            }
            var result = (battle.Tick, battle.Hero.Health, battle.Kills, battle.Casts, battle.Result);
            Console.WriteLine($"Waves {speed}x {result}, waves={battle.Wave}, gaps={gaps}");
            expected ??= result;
            Require(result == expected, "Wave speed mismatch");
            if (battle.Result == DuelResult.Victory)
                Require(gaps == setup.Waves.Count - 1 && battle.Kills == setup.Waves.Sum(w => w.Count),
                    "Victory before the last configured wave");
            Require(!battle.Advance(1) && !battle.RequestBlast(), "Input after settlement");
        }
    }

    // Keep the input and status regression independent of future balance changes.
    private static void CheckMoveAndCast()
    {
        var setup = new BattleSetup
        {
            TickRate = 20, HalfWidth = 250, HalfHeight = 120, MaxTicks = 200, MaxEnemies = 1,
            Start = new BattlePoint(-85, 0),
            Hero = new FighterSetup
            {
                Stats = new ActorStats { MaxHealth = 500 }, Speed = 10, Radius = 20,
                Attack = new SkillDefinition { Id = 1, Range = 10, HitDelayTicks = 1, CooldownTicks = 10 }
            },
            ActiveSkill = new SkillDefinition
            {
                Id = 2, AreaRadius = 165, HitDelayTicks = 3, CooldownTicks = 46, FixedDamage = 178,
                Statuses = new[] { new BuffDefinition { Id = 3, Control = 6, Duration = 30 } }
            }
        };
        setup.Waves.Add(new WaveSetup
        {
            Count = 1, SpawnX = 235, Enemy = new FighterSetup
            {
                Stats = new ActorStats { MaxHealth = 265 }, Speed = 5, Radius = 20,
                Attack = new SkillDefinition { Id = 4, Range = 50, HitDelayTicks = 5, CooldownTicks = 22 }
            }
        });
        using (var battle = new WaveBattle(20261215, setup))
        {
            int enemyX = battle.EnemyAt(0).Position.X;
            battle.SetMove(-100, 100);
            for (int i = 0; i < 32; i++) battle.Advance(0.05);
            Require(battle.Hero.Position.X == -setup.HalfWidth &&
                    battle.Hero.Position.Y == setup.HalfHeight, "Player input and arena bounds");
            Require(battle.EnemyAt(0).Position.X < enemyX, "Monster chase");
            battle.Speed = 0;
            Require(!battle.RequestBlast() && !battle.Advance(2) && battle.Tick == 32, "Paused commands");
            battle.Speed = 1;
            battle.SetMove(100, 0);
            battle.Advance(0.05);
            battle.SetMove(0, 0);
            var stopped = battle.Hero.Position;
            Require(battle.RequestBlast() && !battle.RequestBlast(), "Duplicate cast");
            battle.Advance(0.05);
            Require(battle.CooldownTicks == 45 && battle.EnemyAt(0).Health == 265,
                "Cooldown must start at cast, not impact");
            battle.Advance(0.10);
            const int frozen = 0;
            var enemy = battle.EnemyAt(frozen);
            Require(battle.Casts == 1 && battle.IsFrozen(frozen) && enemy.Health == 87, "Ice blast");
            Require(!battle.RequestBlast() && battle.CooldownTicks > 0, "Cooldown ignored");
            battle.Advance(0.5);
            Require(battle.Hero.Position.DistanceSquared(stopped) == 0 &&
                    battle.EnemyAt(frozen).Position.DistanceSquared(enemy.Position) == 0, "Stop or freeze");
            battle.Advance(0.75);
            battle.Advance(0.5);
            Require(!battle.IsFrozen(frozen), "Freeze did not expire");
            battle.Advance(0.4);
            Require(battle.CanCast && battle.CooldownTicks == 0, "Cooldown exceeded the configured interval");
        }

        using (var timeout = new WaveBattle(1, setup, maxTicks: 3))
        {
            timeout.Advance(0.25);
            Require(timeout.Result == DuelResult.Draw && timeout.Tick == 3, "Timeout settlement");
        }

    }

    private static void CheckWavesAndPassives()
    {
        var stats = new ActorStats { MaxHealth = 100, Attack = 100 };
        var skill = new SkillDefinition { Id = 1, FixedDamage = 100, HitDelayTicks = 1, CooldownTicks = 1 };
        using var team = new TeamBattle(1337, 20, 10000, false);
        var battle = team.World;
        var anchor = team.Add(true, stats, skill, 9999);
        var opposing = team.Add(false, stats, skill, 9999);
        int baseline = battle.RegisteredComponents;
        int errors = 0, retired = 0, leaked = 0;
        anchor.World.ErrorLog = _ => errors++;
        var chain = new Queue<BattleActor>();
        battle.ActorDied += victim =>
        {
            retired++;
            if (battle.TryGetActor(victim.Id, out _)) leaked++;
            if (chain.Count != 0) chain.Dequeue().CurrentHealth.SetDie();
        };
        for (int wave = 0; wave < 10; wave++)
        {
            for (int i = 0; i < 200; i++)
            {
                var unit = team.Add(i % 2 == 0, stats, skill, 9999);
                anchor.ListenActionPoint(ActionPointType.PostReceiveDamage, _ => leaked++, unit);
                chain.Enqueue(unit);
            }
            chain.Dequeue().CurrentHealth.SetDie();
            battle.Step();
            anchor.TriggerActionPoint(ActionPointType.PostReceiveDamage, opposing);
            Require(battle.ActiveActors == 2 && battle.Space.Count == 2 && team.LeftAlive == 1 && team.RightAlive == 1 &&
                battle.RegisteredComponents == baseline && anchor.World.Entities[typeof(SubscribeSubject)].Count == 0 &&
                anchor.World.Entities[typeof(BattleActor)].Count == 2, "Wave did not release its EC state");
        }
        Require(errors == 0 && leaked == 0 && retired == 2000, "Chain kill or listener cleanup failed");
        Console.WriteLine($"Chain check: deaths={retired} alive={battle.ActiveActors} components={battle.RegisteredComponents} leaked={leaked}");
        var weak = SpawnAndRelease(team, stats, skill);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        Require(!weak.IsAlive && battle.ActiveActors == 2, "A dead combatant is still strongly referenced");
        GC.KeepAlive(team);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference SpawnAndRelease(TeamBattle team, ActorStats stats, SkillDefinition skill)
    {
        var unit = team.Add(false, stats, skill, 100);
        var weak = new WeakReference(unit);
        unit.CurrentHealth.SetDie();
        team.World.Step();
        return weak;
    }

    private static void CheckLifecycle()
    {
        var stats = new ActorStats { MaxHealth = 100, Attack = 100 };
        var skill = new SkillDefinition { Id = 1, FixedDamage = 100, HitDelayTicks = 1, CooldownTicks = 1 };
        using var battle = new BattleWorld(41, 20, true);
        var hero = battle.Spawn(stats, skill);
        var target = battle.Spawn(stats, skill);
        int subscribed = 0, deaths = 0, late = 0, calls = 0;
        hero.Subscribe<EntityDeadEvent>(_ => subscribed++, target);
        Action<Entity> register = _ =>
        {
            hero.ListenActionPoint(ActionPointType.PostReceiveCure, __ => { });
            hero.ListenActionPoint(ActionPointType.PostCauseDamage, __ => late++);
        };
        hero.ListenActionPoint(ActionPointType.PostCauseDamage, register);
        Action<Entity> once = null!;
        once = _ => { calls++; hero.UnListenActionPoint(ActionPointType.PostCauseDamage, once); };
        hero.ListenActionPoint(ActionPointType.PostCauseDamage, once);
        battle.ActorDied += _ => deaths++;
        battle.TryCast(hero, target);
        battle.Step();
        hero.Publish(new EntityDeadEvent());
        Require(calls == 1 && late == 0 && deaths == 1 && subscribed == 0 && target.IsDisposed,
            "Callback changes, scoped subscription and deferred disposal");
        Require(hero.World.Entities[typeof(BattleActor)].Count == 1 &&
            !hero.World.AllComponents.Any(x => x.IsDisposed), "Retired actor still scheduled");
        int errors = 0;
        hero.World.ErrorLog = _ => errors++;
        Action<Entity> badPassive = _ => throw new InvalidOperationException("Bad passive");
        Action<BattleActor> badDeath = _ => throw new InvalidOperationException("Bad death listener");
        hero.ListenActionPoint(ActionPointType.PostCauseDamage, badPassive);
        battle.ActorDied += badDeath;
        var next = battle.Spawn(stats, skill);
        battle.TryCast(hero, next);
        battle.Step();
        Require(errors == 2 && next.IsDisposed && deaths == 2 && calls == 1 && late == 1,
            "Failed listener interrupted settlement");
        hero.ListenActionPoint(ActionPointType.PreSpell, e => hero.TriggerActionPoint(ActionPointType.PreSpell, e));
        hero.TriggerActionPoint(ActionPointType.PreSpell, hero);
        Require(errors == 3, "Unbounded recursive passive");
        hero.UnListenActionPoint(ActionPointType.PostCauseDamage, register);
        hero.UnListenActionPoint(ActionPointType.PostCauseDamage, badPassive);
        battle.ActorDied -= badDeath;
        int steady = battle.RegisteredComponents;
        for (int wave = 0; wave < 10; wave++)
        {
            for (int i = 0; i < 200; i++)
            {
                var victim = battle.Spawn(stats, skill);
                var damage = hero.AddChild<DamageEvent>();
                damage.Target = victim;
                damage.DamageValue = 100;
                damage.Resolve(hero, hero.World);
                Entity.Destroy(damage);
            }
            battle.Step();
            battle.Views.Clear();
            Require(hero.World.Entities[typeof(BattleActor)].Count == 1 && battle.RegisteredComponents == steady &&
                battle.ActiveActors == 1 && battle.Space.Count == 1 && hero.World.Children.Count == 1,
                "Wave cleanup");
        }
        Require(errors == 3 && deaths == 2002, "Duplicate death notifications");
        var combined = ActionPointType.PostSpell | ActionPointType.PreGiveAttack;
        int groupedCalls = 0;
        hero.ListenActionPoint(ActionPointType.PostSpell, _ =>
            hero.ListenActionPoint(combined, __ => groupedCalls++));
        hero.ListenActionPoint(combined, _ => { });
        hero.TriggerActionPoint(ActionPointType.PostSpell, hero);
        Require(groupedCalls == 0, "New listener in a later flag group ran too early");
        hero.TriggerActionPoint(ActionPointType.PostSpell, hero);
        Require(groupedCalls == 1, "Flag group listener missing on next dispatch");
        Console.WriteLine($"Wave check: deaths={deaths} survivors={battle.ActiveActors} components={steady}");
    }

    private static void CheckSpace()
    {
        using var battle = new BattleWorld(73, 20, true);
        var stats = new ActorStats { MaxHealth = 200, Attack = 30 };
        var skill = new SkillDefinition { Id = 9, FixedDamage = 50, HitDelayTicks = 1, CooldownTicks = 1,
            ProjectileRadius = 5, ProjectileSpeed = 1200, AreaRadius = 80 };
        BattleActor Unit(int team, int x, int y)
        {
            var actor = battle.Spawn(stats, skill);
            actor.SetTeam(team);
            battle.Space.Place(actor, new BattlePoint(x, y), 10, 200);
            return actor;
        }
        var caster = Unit(1, -500, 0);
        var friend = Unit(1, -200, 0);
        var near = Unit(2, -10, 0);
        var adjacent = Unit(2, -10, 90);
        var far = Unit(2, 500, 0);
        Require(!battle.TryCast(caster, friend) && !battle.TryCast(caster, caster), "Friendly fire");
        Require(battle.TryCast(caster, far), "Projectile launch");
        battle.Step();
        Require(near.CurrentHealth.Value == 150 && adjacent.CurrentHealth.Value == 150 &&
            far.CurrentHealth.Value == 200 && friend.CurrentHealth.Value == 200 &&
            battle.Collisions == 1 && battle.AreaHits == 2, "Swept first hit and inclusive splash");
        skill.AreaRadius = 0;
        skill.Pierce = 1;
        skill.FalloffPercent = 20;
        Require(battle.TryCast(caster, far, skill), "Piercing cast");
        battle.Step();
        Require(near.CurrentHealth.Value == 100 && far.CurrentHealth.Value == 160 && battle.ProjectileCount == 0,
            "Pierce once per target, including the end of the segment");
        battle.Space.Place(near, new BattlePoint(0, -100), 10, 200);
        battle.Space.MoveTo(near, new BattlePoint(0, 100));
        skill.Pierce = 0;
        battle.TryCast(caster, far, skill);
        battle.Step();
        Require(near.CurrentHealth.Value == 50 && far.CurrentHealth.Value == 160, "Crossing target collision");
        skill.ProjectileSpeed = 0;
        skill.LineWidth = 30;
        battle.TryCastAt(caster, far.Point, skill);
        battle.Step();
        Require(far.CurrentHealth.Value == 110 && near.CurrentHealth.Value == 50, "Line width and ally exclusion");
        battle.Speed = 8;
        long start = battle.TickNumber;
        for (int i = 0; i < 150; i++) battle.Advance(1d / 15);
        Require(battle.TickNumber - start == 1600 && battle.PendingTicks < 1, "8x at 15 input frames per second");
    }

    private static void CheckStatus()
    {
        using var battle = new BattleWorld(1);
        var stats = new ActorStats { MaxHealth = 100, Attack = 10 };
        var skill = new SkillDefinition { Id = 6, FixedDamage = 10, HitDelayTicks = 1, CooldownTicks = 1,
            Statuses = new[] { new BuffDefinition { Id = 91, Duration = 4, Interval = 2, PeriodicDamage = 5,
                SpeedPercent = -50, Control = 4 } } };
        var a = battle.Spawn(stats, skill);
        var b = battle.Spawn(stats, skill);
        battle.TryCast(a, b);
        battle.Step();
        Require(!battle.TryCast(b, a) && b.Attributes.MoveSpeed.Value == .5f, "Silence and slow");
        battle.TryCast(a, b);
        battle.Step();
        Require(b.GetComponent<CombatStatuses>().Count == 1 && b.Attributes.MoveSpeed.Value == .5f,
            "Refresh should not stack modifiers");
        for (int i = 0; i < 4; i++) battle.Step();
        Require(b.CurrentHealth.Value == 70 && b.ControlMask == 0 && b.Attributes.MoveSpeed.Value == 1,
            "Periodic damage and expiry");
        var shield = new SkillDefinition { Id = 7, Shield = 30, HitDelayTicks = 1, CooldownTicks = 1 };
        Require(battle.TryCast(b, b, shield), "Shield cast");
        battle.Step();
        a.CurrentHealth.Minus(90);
        skill.Statuses = null;
        skill.FixedDamage = 200;
        skill.LifeStealPercent = 50;
        battle.TryCast(a, b, skill);
        battle.Step();
        Require(a.CurrentHealth.Value == 45 && b.IsDisposed, "Lifesteal only from actual health lost");
        for (int i = 0; i < 10000; i++) Require(battle.RollCritical(1) && !battle.RollCritical(0), "Crit endpoints");
    }

    private static void CheckTeamPlayback(ActorStats stats, SkillDefinition skill)
    {
        using var baseline = new TeamBattle(729, captureViews: false);
        using var playback = new BattleModule().CreateTeamBattle(729, 20, 1200, true);
        var pairs = new List<(BattleActor reference, BattleActor actual)>();
        stats.CriticalProbability = 0.2f;
        for (int i = 0; i < 80; i++)
        {
            bool left = i % 2 == 0;
            pairs.Add((baseline.Add(left, stats, skill, i % 3), playback.Add(left, stats, skill, i % 3)));
        }

        int[] speeds = { 1, 4, 0, 8, 2 };
        int[] frameMs = { 16, 35, 60, 220, 8, 17 };
        int frames = 0;
        while (!playback.World.IsFinished && frames < 4000)
        {
            int speed = speeds[frames % speeds.Length];
            playback.World.Speed = speed;
            int steps = playback.World.Advance(frameMs[frames % frameMs.Length] / 1000.0, 5);
            Require(steps <= 5 && (speed != 0 || steps == 0), "Frame budget and pause");
            playback.World.Views.Clear();
            frames++;
        }
        while (!baseline.World.IsFinished) baseline.World.Step();
        Require(playback.World.IsFinished && baseline.World.TickNumber == playback.World.TickNumber,
            "Variable frame time and speed must preserve the final tick");
        foreach (var pair in pairs)
            Require(pair.reference.CurrentHealth.Value == pair.actual.CurrentHealth.Value,
                "Changing playback speed must preserve individual unit health");
    }

    private static void CheckPlayback(ActorStats stats, SkillDefinition skill)
    {
        using var world = new BattleWorld(19, 20, captureViews: true);
        var a = world.Spawn(stats, skill);
        var b = world.Spawn(stats, skill);
        world.BeforeStep += () => world.TryCast(a, b);
        int hits = 0;
        b.ListenActionPoint(ActionPointType.PostReceiveDamage, _ => hits++);
        Require(world.Advance(0.025) == 0, "Retain fractional ticks");
        world.Speed = 0;
        Require(world.Advance(10) == 0 && world.PendingTicks == 0.5, "Pause");
        world.Speed = 2;
        Require(world.Advance(0.0125) == 1 && hits == 0, "Switch speed during windup");
        world.Speed = 8;
        Require(world.Advance(0.05, 3) == 3 && world.PendingTicks == 5, "Bounded catch-up");
        Require(world.Advance(0) == 5 && hits == 2 && world.Views.Count == 2, "Keep every simulation hit");
        var snapshot = world.Views[1];
        Require(snapshot.ActorId == b.Id && snapshot.Damage == 40 && snapshot.Health == 60, "Coalesced damage");
        world.Views.Clear();
        Require(world.Advance(0.1, 16) == 16 && world.Views[0].Died && world.Views[0].Health == 0,
            "Death survives a multi-step frame");
        Require(snapshot.Health == 60 && snapshot.Damage == 40, "Snapshot value lifetime");
        world.Finish();
        Require(world.Advance(1) == 0 && world.PendingTicks == 0, "No steps after completion");
    }
}
