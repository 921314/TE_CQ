using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // A match owns these values. No generated table objects are held by the simulation.
    public sealed class BattleSetup
    {
        public int TickRate, MaxTicks, HalfWidth, HalfHeight;
        public BattlePoint Start;
        public FighterSetup Hero;
        public SkillDefinition ActiveSkill;
        public string ActiveName;
        public readonly List<WaveSetup> Waves = new List<WaveSetup>();
        public int MaxEnemies;
    }

    public sealed class FighterSetup
    {
        public ActorStats Stats;
        public SkillDefinition Attack;
        public int Speed, Radius;
        public string Prefab;
        public float Scale;
    }

    public sealed class WaveSetup
    {
        public FighterSetup Enemy;
        public int Count, GapTicks, SpawnX, MinY, MaxY;
    }
}
