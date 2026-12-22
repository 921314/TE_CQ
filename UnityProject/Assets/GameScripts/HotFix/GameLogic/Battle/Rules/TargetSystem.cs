namespace EGamePlay.Combat
{
    // Use the same preference and tie-breaking for order selection and the HUD.
    // The former reads positions before movement, the latter after the entire batch.
    internal sealed class TargetSystem
    {
        private readonly SpawnSystem enemies;
        public long SelectedId { get; private set; }

        public TargetSystem(SpawnSystem enemies) => this.enemies = enemies;

        public bool CanSelect(long id) => id == 0 || enemies.TryGetSlot(id, out _);
        public void Select(long id) => SelectedId = CanSelect(id) ? id : 0;

        public void OnDeath(BattleActor actor)
        {
            if (actor.Id == SelectedId) SelectedId = 0;
        }

        public int FindSlot(BattlePoint origin)
        {
            if (SelectedId != 0 && enemies.TryGetSlot(SelectedId, out int locked)) return locked;
            int nearest = -1;
            long best = long.MaxValue;
            int count = enemies.Current.Count;
            for (int i = 0; i < count; i++)
            {
                var enemy = enemies.ActiveAt(i);
                if (enemy == null) continue;
                long distance = origin.DistanceSquared(enemy.Point);
                if (distance >= best) continue;
                best = distance;
                nearest = i;
            }
            return nearest;
        }

        // A unit can be reached at its edge. A point is always measured to the exact coordinate.
        public static bool CanAimAtUnit(BattleActor caster, BattleActor target, SkillSpec skill)
        {
            bool allied = target == caster || (caster.Team != 0 && caster.Team == target.Team);
            if (allied != skill.Friendly) return false;
            long reach = (long)skill.Range + target.Radius;
            return skill.Range == 0 || caster.Point.DistanceSquared(target.Point) <= reach * reach;
        }

        public static bool CanAimAtPoint(BattlePoint origin, BattlePoint point, SkillSpec skill)
        {
            if (skill.Friendly || (skill.Delivery == SkillDelivery.Instant && skill.Shape == HitShape.Single))
                return false;
            return skill.Range == 0 || origin.DistanceSquared(point) <= (long)skill.Range * skill.Range;
        }
    }
}
