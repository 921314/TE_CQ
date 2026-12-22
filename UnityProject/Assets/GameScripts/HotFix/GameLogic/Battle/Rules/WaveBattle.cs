using System;

namespace EGamePlay.Combat
{
    // All input is sampled at tick boundaries. A cast pressed during a normal
    // attack's wind-up is buffered once and resolved against a live target.
    public sealed class WaveBattle : BattleSession
    {
        private readonly BattleSetup setup;
        private readonly SkillSpec blast;
        private readonly BattleActor player;
        private readonly SpawnSystem enemies;
        private readonly TargetSystem targets;
        private readonly BattleAISystem enemyAI;
        private readonly int maxTicks;
        private readonly int seed;
        private readonly BattleInputs inputs;
        private readonly string configId;
        private readonly int rulesVersion;
        private BattlePoint move;
        private BattlePoint lastSample;
        private bool castRequested;
        private long nextBlastAt;

        public int Wave => enemies.Wave;
        public int LivingEnemies => enemies.Living;
        public int Kills => enemies.Kills;
        public int Casts { get; private set; }
        public bool IsReplay => inputs.Replaying;
        public event Action<WaveBattle> TickCompleted;
        public BattlePoint BlastCenter { get; private set; }
        public long BlastTick { get; private set; } = -1;
        public int BlastRadius => blast?.AreaRadius ?? 0;
        public int CooldownTicks => (int)Math.Max(0, nextBlastAt - Tick - 1);
        public int WaveWaitTicks => (int)Math.Max(0, enemies.NextWaveAt - Tick);
        public bool CanCast => blast != null && !IsReplay && Result == DuelResult.Playing && Speed > 0 && LivingEnemies > 0 &&
                               !castRequested && !inputs.CastQueued && CooldownTicks == 0 &&
                               TargetSystem.CanAimAtPoint(Hero.Position, Monster.Position, blast);

        protected override void OnPaused() => ClearInput();

        public WaveBattle(int seed, BattleSetup setup, int? maxTicks = null)
            : this(seed, setup, maxTicks, null) { }

        public static WaveBattle Replay(BattleSetup setup, BattleReplay recording)
        {
            if (recording == null) throw new ArgumentNullException(nameof(recording));
            return new WaveBattle(recording.Seed, setup, recording.MaxTicks, recording);
        }

        private WaveBattle(int seed, BattleSetup setup, int? maxTicks, BattleReplay recording)
            : base(new BattleWorld(seed, setup.TickRate, captureViews: true))
        {
            this.setup = setup;
            this.seed = seed;
            this.maxTicks = maxTicks ?? setup.MaxTicks;
            try
            {
                if (this.maxTicks < 1) throw new ArgumentOutOfRangeException(nameof(maxTicks));
                configId = BattleReplay.Fingerprint(setup, out rulesVersion);
                enemies = new SpawnSystem(world, setup);
                targets = new TargetSystem(enemies);
                enemyAI = new BattleAISystem(setup);
                player = SpawnSystem.Spawn(world, setup.Hero, 1, setup.Start);
                blast = setup.ActiveSpec;
                recording?.Validate(setup, player.Id, configId, rulesVersion);
                inputs = new BattleInputs(player.Id, recording);
                player.GetComponent<TimedSkillComponent>().Released = OnReleased;
                Hero = new DuelFighter(player);
                enemies.TrySpawn(Tick, player.Point);
                AfterFrame();
                world.BeforeStep += IssueOrders;
                world.AfterStep += ResolveWave;
                world.ActorDied += enemies.OnDeath;
                world.ActorDied += targets.OnDeath;
            }
            catch
            {
                world.Dispose();
                throw;
            }
        }

        public DuelFighter EnemyAt(int slot) => enemies.SnapshotAt(slot);

        public bool IsFrozen(int slot)
        {
            var enemy = enemies.ActiveAt(slot);
            return enemy != null && (enemy.ControlMask & 6) == 6;
        }

        public void SetMove(int x, int y)
        {
            if (IsReplay || Speed == 0 || Result != DuelResult.Playing) return;
            var direction = new BattlePoint(Math.Clamp(x, -100, 100), Math.Clamp(y, -100, 100));
            direction = default(BattlePoint).Towards(direction, 100);
            if (direction.DistanceSquared(lastSample) == 0) return;
            lastSample = direction;
            var type = direction.X == 0 && direction.Y == 0 ? BattleCommandType.Stop : BattleCommandType.Move;
            inputs.Enqueue(Tick + 1, type, direction);
        }

        public bool SelectTarget(long actorId)
        {
            if (IsReplay || Speed == 0 || Result != DuelResult.Playing) return false;
            if (!targets.CanSelect(actorId)) return false;
            inputs.Enqueue(Tick + 1, BattleCommandType.SelectTarget, target: actorId);
            return true;
        }

        public bool RequestBlast()
        {
            if (!CanCast) return false;
            inputs.Enqueue(Tick + 1, BattleCommandType.Cast, skill: blast.Id);
            return true;
        }

        public void ClearInput()
        {
            if (IsReplay || Result != DuelResult.Playing) return;
            lastSample = move = default;
            castRequested = false;
            inputs.Enqueue(Tick + 1, BattleCommandType.ClearInput);
        }

        public BattleReplay CaptureReplay() => new BattleReplay
        {
            RulesVersion = rulesVersion, StageId = setup.StageId, Seed = seed,
            TickRate = setup.TickRate, MaxTicks = maxTicks, ConfigId = configId, Commands = inputs.Capture()
        };

        private void ReadCommands()
        {
            while (inputs.TryRead(Tick, out var command))
            {
                switch (command.Type)
                {
                    case BattleCommandType.Move: move = new BattlePoint(command.X, command.Y); break;
                    case BattleCommandType.Stop: move = default; break;
                    case BattleCommandType.Cast: castRequested = true; break;
                    case BattleCommandType.SelectTarget: targets.Select(command.TargetId); break;
                    case BattleCommandType.ClearInput:
                        move = default;
                        castRequested = false;
                        break;
                }
            }
        }

        private void OnReleased(SkillSpec skill, BattlePoint center)
        {
            if (skill != blast) return;
            BlastCenter = center;
            BlastTick = Tick;
            Casts++;
        }

        private void IssueOrders()
        {
            enemies.TrySpawn(Tick, player.Point);
            ReadCommands();
            if (move.X == 0 && move.Y == 0) world.Space.Stop(player);
            else world.Space.MoveByInput(player, move, setup.HalfWidth, setup.HalfHeight);

            enemyAI.IssueOrders(world, enemies, player);
            int slot = targets.FindSlot(player.Point);
            if (slot < 0) return;
            var target = enemies.ActiveAt(slot);
            if (!castRequested)
            {
                world.TryCast(player, target);
                return;
            }
            if (blast == null || !TargetSystem.CanAimAtPoint(player.Point, target.Point, blast))
            {
                castRequested = false;
                return;
            }
            if (!world.TryCastAtSpec(player, target.Point, blast)) return;
            castRequested = false;
            nextBlastAt = Tick + blast.CooldownTicks;
        }

        private void ResolveWave()
        {
            Result = VictorySystem.Waves(player.Alive, LivingEnemies, enemies.LastWave, Tick, maxTicks);
            if (Result != DuelResult.Playing) world.Finish();
            else if (LivingEnemies == 0)
            {
                castRequested = false;
                enemies.ScheduleNext(Tick);
            }
            TickCompleted?.Invoke(this);
        }

        protected override void ApplyEnemyChange(BattleViewChange change) => enemies.Apply(change);

        protected override void AfterFrame()
        {
            int slot = targets.FindSlot(Hero.Position);
            Monster = slot < 0 ? default : enemies.SnapshotAt(slot);
        }

        // Called by replay diagnostics at the end of each logic tick, before
        // rendering can merge multiple snapshots. No tracing work on normal frames.
        public void InspectState(Action<long, string, long> write)
        {
            write(0, "Tick", Tick);
            write(0, "Wave", Wave);
            write(0, "Kills", Kills);
            write(0, "LivingEnemies", LivingEnemies);
            write(0, "Result", (int)Result);
            write(0, "CriticalState", world.CriticalState);
            write(0, "Selected", targets.SelectedId);
            write(0, "InputX", move.X);
            write(0, "InputY", move.Y);
            write(0, "NextWave", enemies.NextWaveAt);
            write(0, "BlastTick", BlastTick);
            write(0, "NextBlast", nextBlastAt);
            write(0, "CastBuffered", castRequested ? 1 : 0);
            write(0, "SkillCasts", Casts);
            WriteActor(player, write);
            for (int i = 0; i < enemies.Current.Count; i++)
            {
                var enemy = enemies.ActiveAt(i);
                if (enemy != null) WriteActor(enemy, write);
            }
            world.InspectEffects(write);
            world.InspectPassives(write);
        }

        private static void WriteActor(BattleActor actor, Action<long, string, long> write)
        {
            long id = actor.Id;
            write(id, "HP", actor.CurrentHealth.Value);
            write(id, "Shield", actor.Shield);
            write(id, "X", actor.Point.X);
            write(id, "Y", actor.Point.Y);
            write(id, "Control", actor.ControlMask);
            if (actor.TryGet(out TimedSkillComponent skill)) skill.InspectState(write);
            if (actor.TryGet(out CombatStatuses statuses)) statuses.InspectState(write);
            if (actor.TryGet(out PassiveComponent passives)) passives.InspectState(write);
        }

        protected override void OnClose()
        {
            TickCompleted = null;
            enemies.Clear();
        }
    }
}
