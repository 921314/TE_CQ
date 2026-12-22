using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    public sealed partial class BattleWorld
    {
        // Owned by one battle. An in-progress query holds its list until every hit
        // has resolved, even when a synchronous action point triggers another cast.
        private sealed class HitResolver
        {
            private readonly Stack<List<BattleActor>> available = new Stack<List<BattleActor>>();

            public void Clear() => available.Clear();

            public static BattlePoint Endpoint(BattlePoint start, BattlePoint aim, int range)
            {
                if (range == 0) return aim;
                double distance = Math.Sqrt(start.DistanceSquared(aim));
                if (distance == 0) return start;
                return new BattlePoint(start.X + (int)Math.Round(((double)aim.X - start.X) * range / distance),
                    start.Y + (int)Math.Round(((double)aim.Y - start.Y) * range / distance));
            }

            public void Resolve(BattleWorld world, BattleActor caster, BattleActor target, BattlePoint aim,
                SkillSpec skill, int contacts = 0)
            {
                if (skill.Shape == HitShape.Single)
                {
                    if (target == null) return;
                    // Splash uses full damage at each contact. Only direct hits lose power.
                    int percent = contacts == 0 ? 100 :
                        Math.Max(skill.MinimumPercent, 100 - contacts * skill.FalloffPercent);
                    EffectExecutor.Execute(world, caster, target, skill, percent);
                    return;
                }

                var candidates = available.Count == 0 ? new List<BattleActor>() : available.Pop();
                try
                {
                    if (skill.Shape == HitShape.Line)
                        world.Space.Line(caster, Endpoint(caster.Point, aim, skill.Range), skill.LineWidth, candidates);
                    else
                        world.Space.Circle(caster, aim, skill.AreaRadius, candidates);

                    // Preserve the spatial traversal order and thus the critical roll order.
                    for (int i = 0; i < candidates.Count && caster.Alive; i++)
                    {
                        var victim = candidates[i];
                        if (!victim.Alive) continue;
                        world.AreaHits++;
                        EffectExecutor.Execute(world, caster, victim, skill, 100);
                    }
                }
                finally
                {
                    candidates.Clear();
                    available.Push(candidates);
                }
            }

            public void Sweep(BattleWorld world, BattleActor caster, ref Shot shot, BattlePoint end)
            {
                var skill = shot.Skill;
                while (caster.Alive)
                {
                    var target = world.Space.Sweep(caster, shot.Position, end, skill.ProjectileRadius, shot.Hit);
                    if (target == null) return;
                    world.Collisions++;
                    Resolve(world, caster, target, target.Point, skill, shot.Contacts);
                    if (++shot.Contacts > skill.Pierce) return;
                    shot.Hit ??= new HashSet<long>();
                    shot.Hit.Add(target.Id);
                }
            }
        }
    }
}
