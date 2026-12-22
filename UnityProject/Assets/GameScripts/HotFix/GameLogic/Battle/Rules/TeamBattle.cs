using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // A two-team auto battle with a dense roster of living units on each side.
    public sealed class TeamBattle : ITeamBattle
    {
        private readonly BattleRoster left = new BattleRoster();
        private readonly BattleRoster right = new BattleRoster();
        private readonly List<BattleActor> ready = new List<BattleActor>();
        private readonly List<BattleActor> nearby = new List<BattleActor>();
        private readonly BattleRandom targeting;
        private readonly int maxTicks;

        public BattleWorld World { get; }
        BattleLoop ITeamBattle.World => World;
        public int LeftAlive => left.Count;
        public int RightAlive => right.Count;
        public DuelResult Result { get; private set; }

        public TeamBattle(int seed, int ticksPerSecond = 20, int maxTicks = 1200, bool captureViews = true)
        {
            if (maxTicks < 1) throw new ArgumentOutOfRangeException(nameof(maxTicks));
            this.maxTicks = maxTicks;
            targeting = new BattleRandom(seed ^ 0x54bc217d);
            World = new BattleWorld(seed, ticksPerSecond, captureViews);
            World.BeforeStep += IssueOrders;
            World.RemoveFromRoster = RemoveFighter;
            World.AfterStep += CheckResult;
        }

        public BattleActor Add(bool leftSide, ActorStats stats, SkillDefinition skill, int startDelayTicks = 0) =>
            AddWithSkill(leftSide, stats, World.PrepareSkill(skill), startDelayTicks);

        internal BattleActor AddWithSkill(bool leftSide, ActorStats stats, SkillSpec skill, int startDelayTicks = 0)
        {
            if (startDelayTicks < 0) throw new ArgumentOutOfRangeException(nameof(startDelayTicks));
            var side = leftSide ? left : right;
            var actor = World.SpawnWithSkill(stats, skill);
            var slot = actor.GetComponent<TimedSkillComponent>();
            actor.SetTeam(leftSide ? 1 : 2);
            slot.PrepareForTeamBattle();
            side.Add(actor, slot, World.TickNumber + startDelayTicks);
            return actor;
        }

        public BattleActor AddAt(bool leftSide, ActorStats stats, SkillDefinition skill, BattlePoint position,
            int movementPerTick, int startDelayTicks = 0)
        {
            if (movementPerTick < 0 || skill.Range <= 0) throw new ArgumentOutOfRangeException(nameof(movementPerTick));
            var actor = Add(leftSide, stats, skill, startDelayTicks);
            World.Space.Place(actor, position, 25, movementPerTick, skill.Range);
            return actor;
        }

        private void IssueOrders()
        {
            if (left.Count == 0 || right.Count == 0) return;
            CastReady(left, right);
            CastReady(right, left);
            ready.Clear();
            nearby.Clear();
        }

        private void CastReady(BattleRoster team, BattleRoster enemies)
        {
            team.CollectReady(World.TickNumber, ready);
            foreach (var actor in ready)
            {
                if (actor.AttackRange > 0)
                {
                    // Stagger scans while marching, so a distant wave does not rescan every tick.
                    if (actor.Moving && (actor.Id + World.TickNumber) % 4 != 0) continue;
                    var closest = World.Space.Nearest(actor, actor.AttackRange, nearby);
                    if (closest == null)
                    {
                        var advance = enemies[(int)((actor.Id / 2) % enemies.Count)];
                        World.Space.MoveTo(actor, advance.Point);
                        continue;
                    }
                    World.Space.Stop(actor);
                    World.TryCast(actor, closest);
                    continue;
                }
                var target = enemies[targeting.Next(enemies.Count)];
                World.TryCast(actor, target);
            }
        }

        private void RemoveFighter(BattleActor actor)
        {
            if (!left.Remove(actor)) right.Remove(actor);
        }

        private void CheckResult()
        {
            Result = VictorySystem.Teams(left.Count, right.Count, World.TickNumber, maxTicks);
            if (Result != DuelResult.Playing) World.Finish();
        }

        public void Dispose()
        {
            World.Dispose();
            left.Clear();
            right.Clear();
            ready.Clear();
            nearby.Clear();
        }
    }
}
