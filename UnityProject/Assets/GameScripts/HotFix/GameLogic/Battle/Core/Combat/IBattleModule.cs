using System;

namespace EGamePlay.Combat
{
    [Serializable]
    public struct ActorStats
    {
        public int MaxHealth;
        public int Attack;
        public int Defense;
        public float CriticalProbability;
    }

    [Serializable]
    public struct SkillDefinition
    {
        public int Id;
        public int HitDelayTicks;
        public int CooldownTicks;
        public int FixedDamage;
        public int LifeStealPercent;
        public int AttackBonus;
        public int BuffTicks;
        public int AttackScalePercent;
        public bool DisableCrit;
        public int Heal;
        public int Shield;
        public int Range;
        public int AreaRadius;
        public int ProjectileSpeed;
        public int ProjectileRadius;
        public int Pierce;
        public int FalloffPercent;
        public int MinimumPercent;
        public int LineWidth;
        public int Repeats;
        public int RepeatDelay;
        public BuffDefinition[] Statuses;
    }

    [Serializable]
    public struct BuffDefinition
    {
        public int Id;
        public int Duration;
        public int Control;
        public int AttackPercent;
        public int SpeedPercent;
        public int DamagePercent;
        public int Interval;
        public int PeriodicDamage;
        public int Delay;
    }

    // The host owns the clock and lifetime. The loaded module supplies the rules.
    public interface IBattleModule
    {
        BattleLoop CreateWorld(int seed, int ticksPerSecond, bool captureViews);
        ITeamBattle CreateTeamBattle(int seed, int ticksPerSecond, int maxTicks, bool captureViews);
    }

    public interface ITeamBattle : IDisposable
    {
        BattleLoop World { get; }
        int LeftAlive { get; }
        int RightAlive { get; }
        BattleActor Add(bool leftSide, ActorStats stats, SkillDefinition skill, int startDelayTicks = 0);
        BattleActor AddAt(bool leftSide, ActorStats stats, SkillDefinition skill, BattlePoint position,
            int movementPerTick, int startDelayTicks = 0);
    }
}
