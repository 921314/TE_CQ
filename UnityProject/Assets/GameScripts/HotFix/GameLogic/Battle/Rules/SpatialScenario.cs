using System;

namespace EGamePlay.Combat
{
    // Common formation and skill parameters for the Unity preview and the CLI.
    public static class SpatialScenario
    {
        public static BattleActor Add(ITeamBattle battle, int index, int count, ActorStats stats, SkillDefinition skill)
        {
            int columns = (int)Math.Ceiling(Math.Sqrt(count / 2.0));
            int rank = index / 2;
            bool left = index % 2 == 0;
            int x = (rank % columns * 100 + 440) * (left ? -1 : 1);
            var point = new BattlePoint(x, rank / columns * 100);
            if (skill.Range == 0) skill.Range = 480;
            if (skill.ProjectileSpeed == 0 && skill.AreaRadius == 0 && skill.LineWidth == 0)
            {
                skill.ProjectileSpeed = 85;
                skill.ProjectileRadius = 12;
                skill.AreaRadius = 135;
            }
            return battle.AddAt(left, stats, skill, point, 32, rank % Math.Max(1, skill.CooldownTicks));
        }

        // Retain only values after a hit, so the preview never pins a dead actor graph.
        public struct Snapshot
        {
            private long id;
            private BattlePoint point;
            private int health, shield;

            public Snapshot(BattleActor actor)
            {
                id = actor.Id;
                point = actor.Point;
                health = actor.CurrentHealth.Value;
                shield = actor.Shield;
            }

            public void Apply(BattleViewChange change)
            {
                point = change.Position;
                health = change.Health;
                shield = change.Shield;
            }

            internal ulong Append(ulong hash, BattleLoop world)
            {
                int cooldown = world.TryGetActor(id, out var actor)
                    ? actor.GetComponent<TimedSkillComponent>().CooldownRemainingTicks : 0;
                hash = Mix(hash, health);
                hash = Mix(hash, cooldown);
                hash = Mix(hash, point.X);
                hash = Mix(hash, point.Y);
                return Mix(hash, shield);
            }
        }

        public static ulong StateHash(Snapshot[] snapshots, BattleLoop world)
        {
            ulong hash = 14695981039346656037UL;
            foreach (var snapshot in snapshots) hash = snapshot.Append(hash, world);
            return hash;
        }

        private static ulong Mix(ulong hash, int value) => unchecked((hash ^ (uint)value) * 1099511628211UL);
    }
}
