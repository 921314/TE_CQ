namespace EGamePlay.Combat
{
    public sealed class BattleModule : IBattleModule
    {
#if UNITY_5_3_OR_NEWER
        [UnityEngine.Scripting.Preserve]
#endif
        public BattleModule() { }

        public BattleLoop CreateWorld(int seed, int ticksPerSecond, bool captureViews)
        {
            return new BattleWorld(seed, ticksPerSecond, captureViews);
        }

        public ITeamBattle CreateTeamBattle(int seed, int ticksPerSecond, int maxTicks, bool captureViews)
        {
            return new TeamBattle(seed, ticksPerSecond, maxTicks, captureViews);
        }
    }
}
