using EGamePlay.Combat;
using GameConfig;
using GameLogic;
using Luban;

static partial class Checks
{
    public static void CheckConfig(string? directory)
    {
        CheckMappingFixture();
        var tables = StageRunner.LoadTables(directory);
        var stages = tables.TbBattleStage.DataList;
        Require(stages.Count > 0, "Stage: no stages to verify");
        foreach (var wave in tables.TbBattleWave.DataList)
        {
            Require(wave.Id > 0, $"Wave {wave.Id}: expected a positive id");
            Require(wave.StageId_Ref != null, $"Wave {wave.Id}.stage_id: missing Stage {wave.StageId}");
            Require(wave.EnemyId_Ref != null, $"Wave {wave.Id}.enemy_id: missing Unit {wave.EnemyId}");
        }
        foreach (var unit in tables.TbBattleUnit.DataList)
        {
            Require(unit.Id > 0 && unit.Hp > 0 && unit.Attack >= 0 && unit.Defense >= 0 &&
                unit.Crit is >= 0 and <= 1 && unit.Speed > 0 && unit.Radius > 0 &&
                unit.ScalePct > 0 && !string.IsNullOrWhiteSpace(unit.Prefab),
                $"Unit {unit.Id}: invalid stats, movement or prefab");
            Require(unit.SkillId_Ref?.Kind == "Basic" && unit.SkillId_Ref.Reach > 0,
                $"Unit {unit.Id}.skill_id: expected a reachable Basic skill, got {unit.SkillId}");
        }

        var bindings = tables.TbBattlePassive.DataList.Where(row => row.Enabled).ToLookup(row => row.UnitId);
        var effects = tables.TbBattleSkillEffect.DataList.ToLookup(row => row.SkillId);
        var mapped = new HashSet<int>();
        foreach (var stage in stages.OrderBy(row => row.Id))
        {
            Require(stage.Id > 0, $"Stage {stage.Id}: expected a positive id");
            var setup = BattleConfigMapper.Read(tables, stage.Id);
            var waves = tables.TbBattleWave.DataList.Where(row => row.StageId == stage.Id)
                .OrderBy(row => row.WaveNo).ToArray();
            Require(waves.Length == setup.Waves.Count, $"Stage {stage.Id}: wave count mismatch");
            CheckUnit(stage.HeroId, setup.Hero);
            for (int i = 0; i < waves.Length; i++)
            {
                var row = waves[i];
                var wave = setup.Waves[i];
                Require(wave.Count == row.Count && wave.GapTicks == row.GapTicks && wave.SpawnX == row.SpawnX &&
                    wave.MinY == row.MinY && wave.MaxY == row.MaxY, $"Wave {row.Id}: mapped wave differs");
                CheckUnit(row.EnemyId, wave.Enemy);
            }
            if (stage.ActiveId != 0) CheckSkill(stage.ActiveId, setup.ActiveSpec);
            Console.WriteLine($"Config stage={stage.Id} mode={setup.Mode} waves={setup.Waves.Count}");
            if (setup.Mode == BattleMode.Duel) CheckOpeningDuel(setup);
            else CheckConfiguredWaves(setup);
        }

        var unbound = tables.TbBattleSkill.DataList.Select(row => row.Id).Except(mapped).OrderBy(id => id);
        Console.WriteLine($"Config passed: stages={stages.Count} units={tables.TbBattleUnit.DataList.Count} " +
            $"skills={tables.TbBattleSkill.DataList.Count} effects={tables.TbBattleSkillEffect.DataList.Count} " +
            $"buffs={tables.TbBattleBuff.DataList.Count} passives={tables.TbBattlePassive.DataList.Count} " +
            $"enabledBindings={bindings.Sum(g => g.Count())} unboundSkills=[{string.Join(",", unbound)}]");

        void CheckUnit(int id, FighterSetup unit)
        {
            var source = tables.TbBattleUnit.Get(id);
            Require(unit.Stats.MaxHealth == source.Hp && unit.Stats.Attack == source.Attack &&
                unit.Stats.Defense == source.Defense && unit.Stats.CriticalProbability == source.Crit &&
                unit.Speed == source.Speed && unit.Radius == source.Radius && unit.Prefab == source.Prefab,
                $"Unit {id}: mapped stats or presentation differ");
            CheckSkill(source.SkillId, unit.AttackSpec);
            var expected = bindings[id].OrderBy(row => row.Id).ToArray();
            Require(unit.Passives.Count == expected.Length, $"Unit {id}: passive count mismatch");
            for (int i = 0; i < expected.Length; i++)
            {
                var binding = unit.Passives[i];
                var row = expected[i];
                Require(binding.Id == row.Id && binding.ChanceBp == row.ChanceBp &&
                    binding.CooldownTicks == row.IcdTicks && binding.AllowTriggered == row.AllowTriggered &&
                    binding.ThresholdBp == row.ThresholdBp && binding.Priority == row.Priority &&
                    binding.Event.ToString() == row.TriggerEvent && binding.Condition.ToString() == row.Condition,
                    $"Unit {id} -> Passive {row.Id}: mapped parameters differ");
                CheckSkill(row.SkillId, binding.Skill);
            }
        }

        void CheckSkill(int id, SkillSpec spec)
        {
            var row = tables.TbBattleSkill.Get(id);
            if (spec == null) throw new InvalidDataException($"Skill {id}: missing mapped skill");
            Require(spec.Id == id && spec.Legacy == (row.EffectMode == "Legacy") && spec.Friendly == (row.Aim == "Self") &&
                spec.HitDelayTicks == row.Delay && spec.CooldownTicks == row.Cooldown &&
                spec.Range == row.Reach && spec.AreaRadius == row.Area && spec.IsPassive == (row.Kind == "Passive"),
                $"Skill {id}: mapped delivery differs");
            mapped.Add(id);
            if (spec.Legacy) return;
            var ordered = effects[id].OrderBy(e => e.Seq).ToArray();
            Require(spec.EffectCount == ordered.Length, $"Skill {id}: mapped effect count differs");
            for (int i = 0; i < ordered.Length; i++)
            {
                var effect = spec[i];
                var data = ordered[i];
                int value = data.Op == "ApplyBuff" ? tables.TbBattleBuff.Get(data.BuffId).AttackFlat : data.Value;
                Require(effect.Sequence == data.Seq && effect.Type.ToString() == data.Op &&
                    effect.Recipient.ToString() == data.Recipient && effect.Basis.ToString() == data.Basis &&
                    effect.Value == value && effect.RatioBp == data.RatioBp && effect.CanCrit == data.Crit &&
                    effect.FromSequence == data.FromSeq && effect.Buff.Id == data.BuffId &&
                    effect.DispelType.ToString() == data.DispelType,
                    $"Skill {id} -> SkillEffect {data.Id}: mapped parameters differ at seq {data.Seq}");
                if (data.BuffId == 0) continue;
                var buff = tables.TbBattleBuff.Get(data.BuffId);
                var status = effect.Buff;
                Require(status.Duration == buff.Duration && status.Control == buff.Control &&
                    status.Interval == buff.Interval && status.PeriodicDamage == buff.Dot && status.Delay == buff.Delay &&
                    status.AttackPercent == buff.AttackPct && status.SpeedPercent == buff.SpeedPct &&
                    status.DamagePercent == buff.DamagePct && status.StackPolicy.ToString() == buff.StackPolicy &&
                    status.MaxStacks == buff.MaxStacks && status.SourceScope.ToString() == buff.SourceScope &&
                    (int)status.Tags == buff.Tags && (int)status.ImmuneTags == buff.ImmuneTags &&
                    status.DispelType.ToString() == buff.DispelType,
                    $"Skill {id} -> SkillEffect {data.Id} -> Buff {buff.Id}: mapped status differs");
            }
        }
    }

    // A self-contained two-skill fixture exercises generated readers and ResolveRef even after tuning.
    private static BattleSetup MappingFixture(bool legacy = false, bool dropBasic = false, bool dropActive = false,
        int skillId = 12, int leechSeq = 20, int from = 10, int buffId = 31, string operation = "Damage")
    {
        var effects = new List<object[]>();
        if (!dropBasic)
            effects.Add(new object[] { 101, 11, 10, "Damage", "Hit", "BasicAttack", 0, 0, true, 0, 0, "None" });
        if (!dropActive)
        {
            effects.Add(new object[] { 203, 12, 30, "ApplyBuff", "Hit", "None", 0, 0, false, buffId, 0, "None" });
            effects.Add(new object[] { 202, 12, leechSeq, "LifeSteal", "Caster", "HealthDamage", 0, 1500, false, 0, from, "None" });
            effects.Add(new object[] { 201, skillId, 10, operation, "Hit", "Flat", 123, 0, false, 0, 0, "None" });
        }

        var tables = new Tables(name => name switch
        {
            "battle_tbbattlestage" => Rows(new object[] { 1, "waves", 1, 12, 20, 60, 250, 120, 0, 0 }),
            "battle_tbbattlewave" => Rows(new object[] { 1, 1, 1, 1, 1, 0, 80, 0, 0 }),
            "battle_tbbattleunit" => Rows(new object[] { 1, "unit", 500, 10, 0, 0f, 5, 10, 11, "Cube", 100 }),
            "battle_tbbattleskill" => Rows(
                new object[] { 11, "hit", 1, 5, 0, 60, 0, 0, false, 0, 0, 0, legacy ? "Legacy" : "Rows", "Basic", "EnemyUnit" },
                new object[] { 12, "blast", 1, 5, 0, 0, 100, 0, false, 0, 0, 0, "Rows", "Active", "EnemyPoint" }),
            "battle_tbbattleskilleffect" => Rows(effects.ToArray()),
            "battle_tbbattlebuff" => Rows(new object[] { 31, "freeze", 30, 6, 0, 0, 0, 0, 0, 0, 0,
                "Refresh", 1, "Shared", 0, 0, "None" }),
            "battle_tbbattlepassive" => Rows(),
            _ => throw new InvalidDataException($"Unexpected fixture table {name}")
        });
        return BattleConfigMapper.Read(tables, BattleConfigMapper.Waves);
    }

    private static ByteBuf Rows(params object[][] rows)
    {
        var buffer = new ByteBuf();
        buffer.WriteSize(rows.Length);
        foreach (var row in rows)
        foreach (var field in row)
        {
            switch (field)
            {
                case int number: buffer.WriteInt(number); break;
                case float ratio: buffer.WriteFloat(ratio); break;
                case bool flag: buffer.WriteBool(flag); break;
                case string text: buffer.WriteString(text); break;
                default: throw new InvalidDataException($"Unsupported fixture type {field.GetType()}");
            }
        }
        return buffer;
    }

    private static void CheckMappingFixture()
    {
        static void Reject(Func<BattleSetup> load, string field)
        {
            try { load(); }
            catch (InvalidDataException e) when (e.Message.Contains(field)) { return; }
            throw new InvalidOperationException($"Expected a configuration error for {field}");
        }

        Reject(() => MappingFixture(skillId: 999999), "skill_id");
        Reject(() => MappingFixture(dropBasic: true), "no SkillEffect");
        Reject(() => MappingFixture(dropActive: true), "no SkillEffect");
        Reject(() => MappingFixture(leechSeq: 10), ".seq");
        Reject(() => MappingFixture(from: 30), "from_seq");
        Reject(() => MappingFixture(buffId: 999999), "buff_id");
        Reject(() => MappingFixture(operation: "Unsupported"), "op=");
        Reject(() => MappingFixture(legacy: true), "Legacy");

        var setup = MappingFixture();
        Require(setup.ActiveSpec[0].Value == 123 && setup.ActiveSpec[1].FromSequence == 10,
            "Reversed rows did not reach the ordered spec");
        using var battle = new WaveBattle(20261215, setup);
        int before = battle.Monster.Health;
        Require(battle.RequestBlast(), "Table-driven blast rejected");
        battle.Advance(1d / setup.TickRate);
        Require(battle.Monster.Health == before - 123, "Changed effect did not reach the active skill slot");
        var mixed = MappingFixture(legacy: true, dropBasic: true);
        Require(mixed.Hero.AttackSpec.Legacy && !mixed.ActiveSpec.Legacy, "Mixed source compatibility");
        using var mixedBattle = new WaveBattle(20261215, mixed);
        var actual = mixedBattle.CaptureReplay();
        var expected = battle.CaptureReplay();
        Require(actual.ConfigId == expected.ConfigId && actual.RulesVersion == expected.RulesVersion,
            "Legacy migration changed the effective fingerprint");
        Console.WriteLine($"Table effects: 8 invalid inputs rejected, reversed rows dealt 123 HP, mixed v{actual.RulesVersion} matched");
    }
}
