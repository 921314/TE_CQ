namespace EGamePlay.Combat
{
    // xorshift32 with fixed-width arithmetic, independent of the host's System.Random.
    public sealed class BattleRandom
    {
        private uint state;
        internal uint State => state;

        public BattleRandom(int seed) => state = seed == 0 ? 1u : unchecked((uint)seed);

        public int Next(int count)
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return (int)(((ulong)state * (uint)count) >> 32);
        }
    }
}
