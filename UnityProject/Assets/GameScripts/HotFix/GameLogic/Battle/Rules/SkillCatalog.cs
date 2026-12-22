using System;
using System.Text;

namespace EGamePlay.Combat
{
    [Serializable]
    public sealed class SkillCatalog
    {
        public int TicksPerSecond;
        public SkillDefinition[] Skills;

        // The same repeatable integration check runs from scene assets and from their JSON export.
        public string Verify()
        {
            if (Skills == null || Skills.Length == 0) throw new ArgumentException("No skills in catalog");
            var stats = new ActorStats { MaxHealth = 99999, Attack = 1000, Defense = 300, CriticalProbability = .5f };
            var results = new StringBuilder();
            foreach (var skill in Skills)
            {
                using var battle = new BattleWorld(20261215, TicksPerSecond, true);
                var source = battle.Spawn(stats, skill);
                var target = battle.Spawn(stats, skill);
                source.SetTeam(1);
                target.SetTeam(2);
                source.CurrentHealth.Minus(30000);
                battle.Space.Place(source, new BattlePoint(0, 0));
                battle.Space.Place(target, new BattlePoint(300, 0));
                bool friendly = skill.Heal > 0 || skill.Shield > 0;
                if (!battle.TryCast(source, friendly ? source : target))
                    throw new InvalidOperationException($"Unable to cast {skill.Id}");
                int added = 0, expired = 0;
                target.Subscribe<StatusChanged>(ev =>
                {
                    if (ev.Removed) expired++;
                    else if (ev.Stacks == 1) added++;
                });
                for (int tick = 0; tick < skill.HitDelayTicks + TicksPerSecond * 8; tick++) battle.Step();
                if (added != expired || target.ControlMask != 0 || battle.ProjectileCount != 0)
                    throw new InvalidOperationException($"Incomplete effects for {skill.Id}");
                if (!friendly && target.CurrentHealth.Value == stats.MaxHealth)
                    throw new InvalidOperationException($"No damage for {skill.Id}");
                results.Append($"{skill.Id}:{source.CurrentHealth.Value}/{target.CurrentHealth.Value}/{source.Shield}/{added} ");
            }
            return results.ToString().TrimEnd();
        }
    }
}
