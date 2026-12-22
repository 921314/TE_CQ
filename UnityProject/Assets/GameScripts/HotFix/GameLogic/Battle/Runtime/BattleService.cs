using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using EGamePlay.Combat;
using TEngine;
using UnityEngine;

namespace GameLogic
{
    public enum BattleState { Idle, Loading, Running, Finished, Failed }

    public sealed class BattleService : Singleton<BattleService>, IUpdate
    {
        public static readonly int HudChanged = RuntimeId.ToRuntimeId("Battle.HudChanged");

        private CancellationTokenSource loading;
        private IBattleSession session;
        private BattlePresenter presenter;
        private BattleViewPool views;
        private int seed;
        private BattleReplay playback;

        public BattleState State { get; private set; }
        public DuelResult Result { get; private set; }
        public DuelFighter Hero { get; private set; }
        public DuelFighter Monster { get; private set; }
        public long Tick { get; private set; }
        public int Speed { get; private set; }
        public int ResumeSpeed { get; private set; }
        public bool IsWaveMode { get; private set; }
        public bool IsReplay => playback != null;
        public BattleReplay LastReplay { get; private set; }
        public int StageId { get; private set; }
        public int TickRate { get; private set; }
        public int WaveCount { get; private set; }
        public string ActiveSkillName { get; private set; }
        public int Wave { get; private set; }
        public int Kills { get; private set; }
        public int LivingEnemies { get; private set; }
        public int WaveWaitTicks { get; private set; }
        public int CooldownTicks { get; private set; }
        public bool CanCast => session is WaveBattle waves && waves.CanCast;

        public void StartBattle(int seed = 20261215) => StartStage(BattleConfigMapper.Duel, seed);
        public void StartWaves(int seed = 20261215) => StartStage(BattleConfigMapper.Waves, seed);
        public void Restart() => StartStage(StageId, seed);

        public void StartStage(int stageId, int battleSeed = 20261215)
            => StartSession(stageId, battleSeed, null);

        public void PlayReplay(BattleReplay recording)
        {
            if (recording == null || BattleConfigMapper.ModeFor(recording.StageId) != BattleMode.Waves)
                throw new ArgumentException("Expected a wave battle recording.", nameof(recording));
            StartSession(recording.StageId, recording.Seed, recording);
        }

        private void StartSession(int stageId, int battleSeed, BattleReplay recording)
        {
            CloseSession();
            playback = recording;
            seed = battleSeed;
            StageId = stageId;
            IsWaveMode = BattleConfigMapper.ModeFor(stageId) == BattleMode.Waves;
            WaveCount = TickRate = 0;
            ActiveSkillName = null;
            Wave = Kills = LivingEnemies = WaveWaitTicks = CooldownTicks = 0;
            Hero = Monster = default;
            Result = DuelResult.Playing;
            Tick = 0;
            Speed = ResumeSpeed = 1;
            State = BattleState.Loading;
            var request = new CancellationTokenSource();
            loading = request;
            GameEvent.Send(HudChanged);
            LoadBattle(stageId, battleSeed, request).Forget();
        }

        private async UniTask LoadBattle(int stageId, int battleSeed, CancellationTokenSource request)
        {
            BattlePresenter view = null;
            try
            {
                request.Token.ThrowIfCancellationRequested();
                var setup = BattleConfigMapper.Read(ConfigSystem.Instance.Tables, stageId);
                views ??= new BattleViewPool();
                view = new BattlePresenter(views, setup);
                await view.LoadAsync(request.Token);
                request.Token.ThrowIfCancellationRequested();
                session = BattleSession.Create(setup, battleSeed, playback);
                presenter = view;
                TickRate = setup.TickRate;
                WaveCount = setup.Waves.Count;
                ActiveSkillName = setup.ActiveName;
                SyncFrame();
                State = BattleState.Running;
            }
            catch (OperationCanceledException) when (request.IsCancellationRequested)
            {
                view?.Dispose();
                return;
            }
            catch (Exception error)
            {
                view?.Dispose();
                if (request.IsCancellationRequested) return;
                presenter = null;
                session?.Dispose();
                session = null;
                State = BattleState.Failed;
                Debug.LogException(error);
            }
            finally
            {
                if (loading == request) loading = null;
                request.Dispose();
            }
            GameEvent.Send(HudChanged);
        }

        public void SetSpeed(int speed)
        {
            if (speed < 0) throw new ArgumentOutOfRangeException(nameof(speed));
            if (State != BattleState.Running || speed == Speed) return;
            if (speed > 0) ResumeSpeed = speed;
            Speed = speed;
            session.Speed = speed;
            GameEvent.Send(HudChanged);
        }

        public void TogglePause() => SetSpeed(Speed == 0 ? ResumeSpeed : 0);

        public void SetMove(int x, int y)
        {
            if (session is WaveBattle waves) waves.SetMove(x, y);
        }

        public void ClearInput()
        {
            if (session is WaveBattle waves) waves.ClearInput();
        }

        public bool RequestBlast() => session is WaveBattle waves && waves.RequestBlast();
        public bool SelectTarget(long actorId) => session is WaveBattle waves && waves.SelectTarget(actorId);

        private void SyncFrame()
        {
            Hero = session.Hero;
            Monster = session.Monster;
            Tick = session.Tick;
            if (session is WaveBattle waves)
            {
                Wave = waves.Wave;
                LivingEnemies = waves.LivingEnemies;
                Kills = waves.Kills;
                WaveWaitTicks = waves.WaveWaitTicks;
                CooldownTicks = waves.CooldownTicks;
            }
            presenter.Render(session);
        }

        public void OnUpdate()
        {
            if (State != BattleState.Running) return;
            if (!session.Advance(Time.unscaledDeltaTime))
            {
                presenter.Render(session, advanced: false);
                return;
            }
            bool changed = Hero.Health != session.Hero.Health || Hero.MaxHealth != session.Hero.MaxHealth ||
                Monster.Health != session.Monster.Health || Monster.MaxHealth != session.Monster.MaxHealth ||
                Hero.Shield != session.Hero.Shield || Monster.Shield != session.Monster.Shield ||
                Monster.Id != session.Monster.Id;
            if (session is WaveBattle waves)
                changed |= Wave != waves.Wave || LivingEnemies != waves.LivingEnemies;
            SyncFrame();
            if (session.Result != DuelResult.Playing)
            {
                if (session is WaveBattle completed && !completed.IsReplay)
                    LastReplay = completed.CaptureReplay();
                Result = session.Result;
                State = BattleState.Finished;
                CloseSession();
                changed = true;
            }
            if (changed) GameEvent.Send(HudChanged);
        }

        public void EndBattle()
        {
            CloseSession();
            views?.Dispose();
            views = null;
            State = BattleState.Idle;
            GameEvent.Send(HudChanged);
        }

        private void CloseSession()
        {
            loading?.Cancel();
            loading = null;
            presenter?.Dispose();
            presenter = null;
            session?.Dispose();
            session = null;
        }

        protected override void OnRelease()
        {
            CloseSession();
            views?.Dispose();
            views = null;
            State = BattleState.Idle;
        }
    }
}
