namespace EGamePlay.Combat
{
    // Countdown runs in the AOT component loop. Dispatch gameplay only when a timer fires.
    public abstract class SkillClock : Component
    {
        private long pendingTarget;
        public int CooldownRemainingTicks { get; private set; }
        public int TicksUntilHit { get; private set; }

        protected bool StartCast(BattleActor target, int delayTicks, int cooldownTicks)
        {
            if (!Enable || TicksUntilHit > 0) return false;
            pendingTarget = target?.Id ?? 0;
            TicksUntilHit = delayTicks;
            CooldownRemainingTicks = cooldownTicks;
            return true;
        }

        public sealed override void Update()
        {
            if (CooldownRemainingTicks > 0) CooldownRemainingTicks--;
            if (TicksUntilHit == 0 || --TicksUntilHit > 0) return;

            long targetId = pendingTarget;
            pendingTarget = 0;
            if (targetId == 0) OnHit(null);
            else if (GetEntity<BattleActor>().Battle.TryGetActor(targetId, out var target) && target.Alive)
                OnHit(target);
        }

        public override void OnDestroy()
        {
            pendingTarget = 0;
        }

        protected abstract void OnHit(BattleActor target);
    }
}
