using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using EGamePlay.Combat;
using UnityEngine;

namespace GameLogic
{
    internal sealed class BattlePresenter : IDisposable
    {
        internal static readonly Color HeroColor = new Color32(52, 206, 192, 255);
        internal static readonly Color MonsterColor = new Color32(255, 112, 85, 255);
        private static readonly int Tint = Shader.PropertyToID("_Color");
        private static readonly Color IceColor = new Color32(130, 203, 255, 255);

        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        private readonly BattleViewPool pool;
        private readonly BattleSetup setup;
        private readonly Dictionary<string, BattleView[]> groups = new Dictionary<string, BattleView[]>();
        private BattleView hero;
        private BattleView[] current;
        private BattleView effect;
        private Camera camera;
        private float lastScale;

        public BattlePresenter(BattleViewPool pool, BattleSetup setup)
        {
            this.pool = pool;
            this.setup = setup;
        }

        public async UniTask LoadAsync(CancellationToken token)
        {
            camera = Camera.main;
            if (!camera) throw new InvalidOperationException("Battle requires the main camera.");
            hero = await pool.Rent(setup.Hero.Prefab, "BattleHero", token);
            // Reserve peak concurrent demand per address so no async loading runs in a simulation tick.
            foreach (var wave in setup.Waves)
            {
                string address = wave.Enemy.Prefab;
                if (!groups.TryGetValue(address, out var slots) || slots.Length < wave.Count)
                    groups[address] = new BattleView[wave.Count];
            }
            foreach (var group in groups)
            {
                for (int i = 0; i < group.Value.Length; i++)
                    group.Value[i] = await pool.Rent(group.Key, i == 0 ? "BattleMonster" : $"BattleMonster{i + 1}", token);
            }
            token.ThrowIfCancellationRequested();
            if (setup.ActiveSkill.Id != 0)
            {
                effect = pool.RentBlast();
                effect.Body.enabled = false;
                effect.Body.gameObject.SetActive(true);
            }
        }

        public void Render(IBattleSession session, bool advanced = true)
        {
            float halfHeight = camera.orthographicSize;
            float scale = Mathf.Min(halfHeight * camera.aspect / (setup.HalfWidth * 0.01f + 0.6f),
                halfHeight * 0.45f / (setup.HalfHeight * 0.01f + 0.6f));
            if (!advanced && Mathf.Approximately(lastScale, scale)) return;
            lastScale = scale;
            Draw(hero.Body, session.Hero, HeroColor, scale, session.Tick, setup.Hero.Scale);
            if (session is WaveBattle waves)
            {
                var unit = setup.Waves[waves.Wave - 1].Enemy;
                var next = groups[unit.Prefab];
                if (current != next && current != null)
                    foreach (var view in current) view.Body.gameObject.SetActive(false);
                current = next;
                for (int i = 0; i < current.Length; i++)
                {
                    var enemy = waves.EnemyAt(i);
                    Color color = waves.IsFrozen(i) ? IceColor : MonsterColor;
                    Draw(current[i].Body, enemy, color, scale, waves.Tick, unit.Scale);
                }
                var blast = (LineRenderer)effect.Body;
                long age = waves.Tick - waves.BlastTick;
                blast.enabled = waves.BlastTick >= 0 && age >= 0 && age < 10;
                if (blast.enabled)
                {
                    var center = waves.BlastCenter;
                    blast.transform.position = new Vector3(center.X * 0.01f * scale, center.Y * 0.01f * scale, -0.5f);
                    blast.transform.localScale = Vector3.one * (waves.BlastRadius * 0.01f * scale);
                    blast.widthMultiplier = (0.09f - age * 0.008f) * scale;
                    blast.startColor = blast.endColor = IceColor;
                }
                return;
            }
            var opponent = setup.Waves[0].Enemy;
            Draw(groups[opponent.Prefab][0].Body, session.Monster, MonsterColor, scale, session.Tick, opponent.Scale);
        }

        private void Draw(Renderer body, DuelFighter fighter, Color color, float scale, long tick, float size)
        {
            bool alive = fighter.Health > 0;
            if (body.gameObject.activeSelf != alive) body.gameObject.SetActive(alive);
            if (!alive) return;

            bool hit = fighter.LastHitTick >= 0 && tick - fighter.LastHitTick < 3;
            var position = fighter.Position;
            body.transform.position = new Vector3(position.X, position.Y, 0) * (0.01f * scale);
            body.transform.localScale = Vector3.one * (size * scale * (hit ? 0.8f : 1f));
            properties.SetColor(Tint, hit ? Color.white : color);
            body.SetPropertyBlock(properties);
        }

        public void Dispose()
        {
            pool.Return(hero);
            pool.Return(effect);
            foreach (var group in groups.Values)
                foreach (var view in group) pool.Return(view);
            groups.Clear();
            current = null;
            hero = null;
            effect = null;
        }
    }
}
