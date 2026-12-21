using System;

namespace EGamePlay.Combat
{
    // All input is sampled at tick boundaries. A cast pressed during a normal
    // attack's wind-up is buffered once and resolved against a live target.
    public sealed class WaveBattle : IBattleSession
    {
        private readonly BattleSetup setup;
        private WaveSetup currentWave;
        private SkillDefinition Blast => setup.ActiveSkill;
        // Fan out instead of converging on the same point in front of the hero.
        private static readonly BattlePoint[] AttackSlots =
        {
            new BattlePoint(45, -50), new BattlePoint(45, 50),
            new BattlePoint(-45, -50), new BattlePoint(-45, 50)
        };
        private readonly BattleWorld world;
        private readonly BattleActor player;
        private readonly DuelFighter[] enemies;
        private readonly int maxTicks;
        private BattlePoint move;
        private bool castRequested;
        private long nextWaveAt;
        private int approachSide;

        public DuelFighter Hero { get; private set; }
        public DuelFighter Monster { get; private set; }
        public DuelResult Result { get; private set; }
        public long Tick => world.TickNumber;
        public int Wave { get; private set; }
        public int LivingEnemies { get; private set; }
        public int Kills { get; private set; }
        public int Casts { get; private set; }
        public BattlePoint BlastCenter { get; private set; }
        public long BlastTick { get; private set; } = -1;
        public int BlastRadius => Blast.AreaRadius;
        public int CooldownTicks => Casts == 0 ? 0 :
            (int)Math.Max(0, BlastTick - Blast.HitDelayTicks + Blast.CooldownTicks - Tick);
        public int WaveWaitTicks => (int)Math.Max(0, nextWaveAt - Tick);
        public bool CanCast => Result == DuelResult.Playing && Speed > 0 && LivingEnemies > 0 &&
                               !castRequested && CooldownTicks == 0 && InBlastRange();
        public double Speed
        {
            get => world.Speed;
            set
            {
                world.Speed = value;
                if (value == 0) ClearInput();
            }
        }

        public WaveBattle(int seed, BattleSetup setup, int? maxTicks = null)
        {
            this.setup = setup;
            this.maxTicks = maxTicks ?? setup.MaxTicks;
            if (this.maxTicks < 1) throw new ArgumentOutOfRangeException(nameof(maxTicks));
            enemies = new DuelFighter[setup.MaxEnemies];
            world = new BattleWorld(seed, setup.TickRate, captureViews: true);
            var hero = setup.Hero;
            player = world.Spawn(hero.Stats, hero.Attack);
            player.SetTeam(1);
            world.Space.Place(player, setup.Start, hero.Radius, hero.Speed);
            Hero = new DuelFighter(player);
            SpawnWave();
            world.BeforeStep += IssueOrders;
            world.AfterStep += ResolveWave;
        }

        public DuelFighter EnemyAt(int slot) => enemies[slot];

        public bool IsFrozen(int slot) => world.TryGetActor(enemies[slot].Id, out var actor) &&
            (actor.ControlMask & 6) == 6;

        private bool InBlastRange() => Blast.Range == 0 ||
            Hero.Position.DistanceSquared(Monster.Position) <= (long)Blast.Range * Blast.Range;

        public void SetMove(int x, int y)
        {
            if (Speed == 0 || Result != DuelResult.Playing) return;
            var direction = new BattlePoint(Math.Clamp(x, -100, 100), Math.Clamp(y, -100, 100));
            move = default(BattlePoint).Towards(direction, 100);
        }

        public bool RequestBlast()
        {
            if (!CanCast) return false;
            castRequested = true;
            return true;
        }

        public void ClearInput()
        {
            move = default;
            castRequested = false;
        }

        private void SpawnWave()
        {
            nextWaveAt = 0;
            Wave++;
            approachSide = player.Point.X <= 0 ? 1 : -1;
            currentWave = setup.Waves[Wave - 1];
            var unit = currentWave.Enemy;
            LivingEnemies = currentWave.Count;
            Array.Clear(enemies, 0, enemies.Length);
            for (int i = 0; i < LivingEnemies; i++)
            {
                var enemy = world.Spawn(unit.Stats, unit.Attack);
                enemy.SetTeam(2);
                int x = currentWave.SpawnX * approachSide;
                int y = LivingEnemies == 1 ? currentWave.MinY :
                    currentWave.MinY + (int)(((long)currentWave.MaxY - currentWave.MinY) * i / (LivingEnemies - 1));
                world.Space.Place(enemy, new BattlePoint(x, y), unit.Radius, unit.Speed);
                enemies[i] = new DuelFighter(enemy);
            }
            SelectTarget();
        }

        private void IssueOrders()
        {
            if (nextWaveAt != 0 && Tick >= nextWaveAt) SpawnWave();
            if (move.X == 0 && move.Y == 0) world.Space.Stop(player);
            else
            {
                int x = player.Point.X + (int)Math.Round(move.X * (setup.Hero.Speed / 100.0));
                int y = player.Point.Y + (int)Math.Round(move.Y * (setup.Hero.Speed / 100.0));
                world.Space.MoveTo(player, new BattlePoint(
                    Math.Clamp(x, -setup.HalfWidth, setup.HalfWidth), Math.Clamp(y, -setup.HalfHeight, setup.HalfHeight)));
            }

            BattleActor closest = null;
            long best = long.MaxValue;
            for (int i = 0; i < enemies.Length; i++)
            {
                if (!world.TryGetActor(enemies[i].Id, out var enemy)) continue;
                long distance = enemy.Point.DistanceSquared(player.Point);
                if (distance < best)
                {
                    best = distance;
                    closest = enemy;
                }
                var slot = AttackSlots[i % AttackSlots.Length];
                int reach = currentWave.Enemy.Attack.Range + player.Radius;
                if (i >= AttackSlots.Length)
                {
                    double angle = i * 2.399963229728653;
                    slot = new BattlePoint((int)(reach * Math.Cos(angle)), (int)(reach * Math.Sin(angle)));
                }
                slot = default(BattlePoint).Towards(slot, reach - 1);
                var destination = new BattlePoint(
                    Math.Clamp(player.Point.X + slot.X * approachSide, -setup.HalfWidth - enemy.Radius, setup.HalfWidth + enemy.Radius),
                    Math.Clamp(player.Point.Y + slot.Y, -setup.HalfHeight - enemy.Radius, setup.HalfHeight + enemy.Radius));
                if (enemy.Point.DistanceSquared(destination) > 0) world.Space.MoveTo(enemy, destination);
                else world.Space.Stop(enemy);
                if (distance <= (long)reach * reach) world.TryCast(enemy, player);
            }
            if (closest == null) return;
            if (!castRequested)
            {
                world.TryCast(player, closest);
                return;
            }
            if (Blast.Range > 0 && best > (long)Blast.Range * Blast.Range)
            {
                castRequested = false;
                return;
            }
            if (!world.TryCastAt(player, closest.Point, Blast)) return;
            castRequested = false;
            BlastCenter = closest.Point;
            BlastTick = Tick + Blast.HitDelayTicks - 1;
            Casts++;
        }

        private void ResolveWave()
        {
            int remaining = world.ActiveActors - (player.Alive ? 1 : 0);
            Kills += LivingEnemies - remaining;
            LivingEnemies = remaining;
            if (!player.Alive) Result = DuelResult.Defeat;
            else if (remaining == 0 && Wave == setup.Waves.Count) Result = DuelResult.Victory;
            else if (Tick >= maxTicks) Result = DuelResult.Draw;
            else if (remaining == 0 && nextWaveAt == 0)
            {
                castRequested = false;
                nextWaveAt = Tick + Math.Max(1, currentWave.GapTicks);
            }
            if (Result != DuelResult.Playing) world.Finish();
        }

        public bool Advance(double elapsedSeconds)
        {
            if (world.Advance(elapsedSeconds, maxSteps: 16) == 0) return false;
            var changes = world.Views;
            for (int i = 0; i < changes.Count; i++)
            {
                var change = changes[i];
                if (change.ActorId == Hero.Id) Hero = new DuelFighter(Hero, change);
                else
                {
                    for (int slot = 0; slot < enemies.Length; slot++)
                    {
                        if (enemies[slot].Id != change.ActorId) continue;
                        enemies[slot] = new DuelFighter(enemies[slot], change);
                        break;
                    }
                }
            }
            changes.Clear();
            SelectTarget();
            return true;
        }

        private void SelectTarget()
        {
            Monster = default;
            long best = long.MaxValue;
            foreach (var enemy in enemies)
            {
                if (enemy.Health <= 0) continue;
                long distance = Hero.Position.DistanceSquared(enemy.Position);
                if (distance >= best) continue;
                best = distance;
                Monster = enemy;
            }
        }

        public void Dispose() => world.Dispose();
    }
}
