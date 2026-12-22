namespace EGamePlay.Combat
{
    // Shared by the main scene and the standalone regression runner.
    public sealed class OpeningDuel : BattleSession
    {
        private readonly TeamBattle match;

        public OpeningDuel(int seed, BattleSetup setup)
            : this(new TeamBattle(seed, setup.TickRate, setup.MaxTicks, captureViews: true), setup) { }

        private OpeningDuel(TeamBattle match, BattleSetup setup) : base(match.World, match)
        {
            this.match = match;
            try
            {
                Hero = Spawn(true, setup.Hero, setup.Start);
                var wave = setup.Waves[0];
                Monster = Spawn(false, wave.Enemy, new BattlePoint(wave.SpawnX, wave.MinY));
            }
            catch
            {
                match.Dispose();
                throw;
            }
        }

        private DuelFighter Spawn(bool left, FighterSetup unit, BattlePoint position)
        {
            var actor = match.AddWithSkill(left, unit.Stats, unit.AttackSpec);
            match.World.Space.Place(actor, position, unit.Radius, unit.Speed, unit.Attack.Range);
            unit.BindPassives(match.World, actor);
            return new DuelFighter(actor);
        }

        protected override void ApplyEnemyChange(BattleViewChange change)
        {
            if (change.ActorId == Monster.Id) Monster = new DuelFighter(Monster, change);
        }

        protected override void AfterFrame() => Result = match.Result;
    }
}
