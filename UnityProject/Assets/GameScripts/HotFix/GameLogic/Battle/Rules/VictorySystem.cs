namespace EGamePlay.Combat
{
    internal static class VictorySystem
    {
        public static DuelResult Teams(int left, int right, long tick, int limit)
        {
            if (left == 0 && right == 0) return DuelResult.Draw;
            if (left == 0) return DuelResult.Defeat;
            if (right == 0) return DuelResult.Victory;
            return tick >= limit ? DuelResult.Draw : DuelResult.Playing;
        }

        public static DuelResult Waves(bool heroAlive, int remaining, bool lastWave, long tick, int limit)
        {
            // Hero death wins a same-tick tie. A final kill on the time limit still counts.
            if (!heroAlive) return DuelResult.Defeat;
            if (remaining == 0 && lastWave) return DuelResult.Victory;
            return tick >= limit ? DuelResult.Draw : DuelResult.Playing;
        }
    }
}
