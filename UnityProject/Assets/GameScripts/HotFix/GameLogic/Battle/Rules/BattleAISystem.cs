using System;

namespace EGamePlay.Combat
{
    // Wave AI only controls enemies. A formation is calculated once per spawn.
    internal sealed class BattleAISystem
    {
        private static readonly BattlePoint[] AttackSlots =
        {
            new BattlePoint(45, -50), new BattlePoint(45, 50),
            new BattlePoint(-45, -50), new BattlePoint(-45, 50)
        };

        private readonly BattleSetup setup;
        private readonly BattlePoint[] offsets;
        private BattlePoint lastPlayerPoint;
        private long reachSquared;
        private int formedWave;

        public BattleAISystem(BattleSetup setup)
        {
            this.setup = setup;
            offsets = new BattlePoint[setup.MaxEnemies];
        }

        public void IssueOrders(BattleWorld world, SpawnSystem enemies, BattleActor player)
        {
            var wave = enemies.Current;
            bool newWave = formedWave != enemies.Wave;
            if (newWave)
            {
                int reach = wave.Enemy.Attack.Range + player.Radius;
                reachSquared = (long)reach * reach;
                for (int i = 0; i < wave.Count; i++)
                    offsets[i] = AttackOffset(i, reach);
                formedWave = enemies.Wave;
            }
            bool refresh = newWave || player.Point.DistanceSquared(lastPlayerPoint) != 0;
            lastPlayerPoint = player.Point;
            for (int i = 0; i < wave.Count; i++)
            {
                var enemy = enemies.ActiveAt(i);
                if (enemy == null) continue;
                if (refresh)
                {
                    var slot = offsets[i];
                    var destination = new BattlePoint(
                        Math.Clamp(player.Point.X + slot.X * enemies.Side, -setup.HalfWidth - enemy.Radius, setup.HalfWidth + enemy.Radius),
                        Math.Clamp(player.Point.Y + slot.Y, -setup.HalfHeight - enemy.Radius, setup.HalfHeight + enemy.Radius));
                    if (enemy.Point.DistanceSquared(destination) > 0) world.Space.MoveTo(enemy, destination);
                    else world.Space.Stop(enemy);
                }
                if (enemy.Point.DistanceSquared(player.Point) <= reachSquared) world.TryCast(enemy, player);
            }
        }

        private static BattlePoint AttackOffset(int index, int reach)
        {
            if (index < AttackSlots.Length) return default(BattlePoint).Towards(AttackSlots[index], reach - 1);
            // Golden angle spreads extra attackers around the player.
            double angle = index * 2.399963229728653;
            var offset = new BattlePoint((int)(reach * Math.Cos(angle)), (int)(reach * Math.Sin(angle)));
            return default(BattlePoint).Towards(offset, reach - 1);
        }
    }
}
