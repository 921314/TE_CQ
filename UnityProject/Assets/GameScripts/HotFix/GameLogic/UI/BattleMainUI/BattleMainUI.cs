using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using TEngine;
using EGamePlay.Combat;

namespace GameLogic
{
    [Window(UILayer.UI,location:"BattleMainUI")]
    class BattleMainUI : UIWindow
    {
        #region 脚本工具生成的代码
        private RectTransform _rectContainer;
        private GameObject _itemTouch;
        private GameObject _goTopInfo;
        private GameObject _itemRoleInfo;
        private GameObject _itemMonsterInfo;
        protected override void ScriptGenerator()
        {
            _rectContainer = FindChildComponent<RectTransform>("m_rectContainer");
            _itemTouch = FindChild("m_rectContainer/m_itemTouch").gameObject;
            _goTopInfo = FindChild("m_goTopInfo").gameObject;
            _itemRoleInfo = FindChild("m_goTopInfo/m_itemRoleInfo").gameObject;
            _itemMonsterInfo = FindChild("m_goTopInfo/m_itemMonsterInfo").gameObject;
        }
        #endregion

        private Slider _heroHp;
        private Slider _monsterHp;
        private Text _heroValue;
        private Text _monsterValue;
        private Text _status;
        private Button _pause;
        private Button _speed;
        private Text _pauseLabel;
        private Text _speedLabel;
        private Button _blast;
        private Button _replay;
        private Text _blastLabel;
        private Text _modeLabel;
        private RectTransform _pad;
        private RectTransform _knob;
        private RectTransform _arrow;
        private int? _pointer;
        private float _height;
        private int _cooldownTenths = -1;
        private int _waitSeconds = -1;

        protected override void BindMemberProperty()
        {
            _status = FindChildComponent<Text>("Text (Legacy)");
            _heroHp = FindChildComponent<Slider>(_itemRoleInfo.transform, "Slider/m_sliderHp");
            _monsterHp = FindChildComponent<Slider>(_itemMonsterInfo.transform, "m_sliderHp");
            _heroValue = FindChildComponent<Text>(_heroHp.transform, "m_tmpHpValue");
            _monsterValue = FindChildComponent<Text>(_monsterHp.transform, "m_tmpHpValue");
        }

        protected override void RegisterEvent()
        {
            AddUIEvent(BattleService.HudChanged, RefreshHud);
        }

        protected override void OnCreate()
        {
            BindJoystick();
            _itemRoleInfo.transform.Find("Slider/m_sliderMp").gameObject.SetActive(false);
            _itemRoleInfo.transform.Find("Slider/m_sliderExp").gameObject.SetActive(false);
            _itemMonsterInfo.transform.Find("m_goName").gameObject.SetActive(false);
            _itemMonsterInfo.transform.Find("m_goInfo").gameObject.SetActive(false);
            var layout = _heroHp.transform.parent.GetComponent<LayoutGroup>();
            if (layout != null) layout.enabled = false;

            Place((RectTransform)_goTopInfo.transform, 0.5f, 0.90f, 0, 710, 48);
            Place((RectTransform)_itemRoleInfo.transform, 0.25f, 0.5f, 0, 330, 44);
            Place((RectTransform)_heroHp.transform.parent, 0.5f, 0.5f, 0, 330, 44);
            Place((RectTransform)_itemMonsterInfo.transform, 0.75f, 0.5f, 0, 330, 44);
            SetupHealth(_heroHp, _heroValue, BattlePresenter.HeroColor);
            SetupHealth(_monsterHp, _monsterValue, BattlePresenter.MonsterColor);
            Place(_status.rectTransform, 0.5f, 0.765f, -90, 510, 46);
            _status.fontSize = 24;
            _status.raycastTarget = false;

            _pause = CreateButton("Pause", -116, TogglePause, out _pauseLabel);
            _speed = CreateButton("Speed", 0, CycleSpeed, out _speedLabel);
            CreateButton("Restart", 116, Restart, out var restartLabel);
            restartLabel.text = "重开";
            _blast = CreateButton("Blast", 267, Cast, out _blastLabel, 154);
            _blast.targetGraphic.color = new Color32(24, 101, 153, 255);
            _replay = CreateButton("Replay", 267, Replay, out var replayLabel, 154);
            replayLabel.text = "回放本局";
            var mode = CreateButton("Mode", 246, SwitchMode, out _modeLabel, 174);
            Place((RectTransform)mode.transform, 0.5f, 0.765f, 246, 174, 44);
            Place(_modeLabel.rectTransform, 0.5f, 0.5f, 0, 170, 44);
            _modeLabel.fontSize = 20;
        }

        protected override void OnRefresh() => RefreshHud();

        protected override void OnSetVisible(bool visible)
        {
            if (!visible) ResetInput();
            if (visible && _pause != null) RefreshHud();
        }

        protected override void OnDestroy() => ResetInput();

        private void BindJoystick()
        {
            var trigger = FindChildComponent<EventTrigger>(_itemTouch.transform, "TouchMove");
            _pad = (RectTransform)trigger.transform.Find("TouchBG");
            _knob = (RectTransform)_pad.Find("TouchButton");
            _arrow = (RectTransform)_pad.Find("ContainerArrow");
            _arrow.gameObject.SetActive(false);
            _pad.anchorMin = _pad.anchorMax = new Vector2(0.5f, 0.5f);
            _pad.anchoredPosition = Vector2.zero;
            BindPointer(trigger, EventTriggerType.PointerDown, OnStickDown);
            BindPointer(trigger, EventTriggerType.Drag, OnStickDrag);
            BindPointer(trigger, EventTriggerType.PointerUp, OnStickUp);
            BindPointer(trigger, EventTriggerType.EndDrag, OnStickUp);
            ResizePad();
        }

        private static void BindPointer(EventTrigger trigger, EventTriggerType type,
            UnityEngine.Events.UnityAction<BaseEventData> callback)
        {
            var entry = new EventTrigger.Entry { eventID = type };
            entry.callback.AddListener(callback);
            trigger.triggers.Add(entry);
        }

        private void ResizePad()
        {
            _height = rectTransform.rect.height;
            float size = Mathf.Clamp(_height * 0.27f, 82, 184);
            Place((RectTransform)_itemTouch.transform, 0.5f, 0.16f, -260, size, size);
            _pad.localScale = Vector3.one * (size / _pad.rect.width);
        }

        private void OnStickDown(BaseEventData data)
        {
            if (_pointer.HasValue || GameModule.Battle.Speed == 0) return;
            _pointer = ((PointerEventData)data).pointerId;
            OnStickDrag(data);
        }

        private void OnStickDrag(BaseEventData data)
        {
            var input = (PointerEventData)data;
            if (_pointer != input.pointerId) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(
                    _pad, input.position, input.pressEventCamera, out var position)) return;
            float radius = (_pad.rect.width - _knob.rect.width) * 0.5f;
            var stick = Vector2.ClampMagnitude(position / radius, 1);
            if (stick.sqrMagnitude < 0.01f) stick = Vector2.zero;
            _knob.anchoredPosition = stick * radius;
            _arrow.gameObject.SetActive(stick != Vector2.zero);
            _arrow.localRotation = Quaternion.Euler(0, 0, Vector2.SignedAngle(Vector2.up, stick));
            SendMove(stick);
        }

        private void OnStickUp(BaseEventData data)
        {
            if (_pointer != ((PointerEventData)data).pointerId) return;
            ReleaseStick();
            GameModule.Battle.SetMove(0, 0);
        }

        private void ReleaseStick()
        {
            _pointer = null;
            if (_knob) _knob.anchoredPosition = Vector2.zero;
            if (_arrow) _arrow.gameObject.SetActive(false);
        }

        private void ResetInput()
        {
            ReleaseStick();
            if (BattleService.IsValid) GameModule.Battle.ClearInput();
        }

        private static void SendMove(Vector2 direction)
        {
            GameModule.Battle.SetMove(Mathf.RoundToInt(direction.x * 100), Mathf.RoundToInt(direction.y * 100));
        }

        protected override void OnUpdate()
        {
            if (!Mathf.Approximately(_height, rectTransform.rect.height)) ResizePad();
            var battle = GameModule.Battle;
            if (!battle.IsWaveMode || battle.State != BattleState.Running || battle.Speed == 0) return;
            if (!Application.isFocused && !Application.isBatchMode)
            {
                ResetInput();
                return;
            }
            if (!_pointer.HasValue)
            {
                int x = (Input.GetKey(KeyCode.D) ? 1 : 0) - (Input.GetKey(KeyCode.A) ? 1 : 0);
                int y = (Input.GetKey(KeyCode.W) ? 1 : 0) - (Input.GetKey(KeyCode.S) ? 1 : 0);
                battle.SetMove(x * 100, y * 100);
            }
            if (Input.GetKeyDown(KeyCode.Q)) Cast();
            UpdateTimers(battle);
        }

        private static void Place(RectTransform rect, float x, float y, float offset, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(x, y);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(offset, 0);
        }

        private static void SetupHealth(Slider slider, Text label, Color color)
        {
            Place((RectTransform)slider.transform, 0.5f, 0.5f, 0, 330, 44);
            slider.interactable = false;
            slider.transition = Selectable.Transition.None;
            // Original fill sprites are already red, so tinting one teal darkens it.
            var fill = slider.fillRect.GetComponent<Image>();
            fill.sprite = null;
            fill.type = Image.Type.Simple;
            fill.color = Color.Lerp(Color.black, color, 0.67f);
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = 22;
        }

        private Button CreateButton(string name, float x, UnityEngine.Events.UnityAction action,
            out Text label, float width = 104)
        {
            var root = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            root.layer = _rectContainer.gameObject.layer;
            root.transform.SetParent(_rectContainer, false);
            Place((RectTransform)root.transform, 0.5f, 0.16f, x, width, 68);
            var button = root.GetComponent<Button>();
            button.targetGraphic = root.GetComponent<Image>();
            button.targetGraphic.color = new Color32(39, 62, 86, 255);
            button.onClick.AddListener(action);
            var child = new GameObject("Label", typeof(RectTransform), typeof(Text));
            child.layer = root.layer;
            child.transform.SetParent(root.transform, false);
            label = child.GetComponent<Text>();
            Place(label.rectTransform, 0.5f, 0.5f, 0, width - 4, 64);
            label.font = _status.font;
            label.fontSize = 23;
            label.alignment = TextAnchor.MiddleCenter;
            label.raycastTarget = false;
            return button;
        }

        private static void TogglePause() => GameModule.Battle.TogglePause();

        private static void CycleSpeed()
        {
            var battle = GameModule.Battle;
            battle.SetSpeed(battle.Speed >= 8 ? 1 : battle.Speed * 2);
        }

        private static void Restart() => GameModule.Battle.Restart();
        private static void Replay() => GameModule.Battle.PlayReplay(GameModule.Battle.LastReplay);

        private static void SwitchMode()
        {
            if (GameModule.Battle.IsWaveMode) GameModule.Battle.StartBattle();
            else GameModule.Battle.StartWaves();
        }

        private static void Cast() => GameModule.Battle.RequestBlast();

        private void UpdateTimers(BattleService battle)
        {
            _blast.interactable = battle.CanCast;
            int tenths = (int)((battle.CooldownTicks * 10L + battle.TickRate - 1) / battle.TickRate);
            if (tenths != _cooldownTenths)
            {
                _cooldownTenths = tenths;
                _blastLabel.text = tenths == 0 ? battle.ActiveSkillName :
                    $"{battle.ActiveSkillName} {tenths / 10}.{tenths % 10}s";
            }
            if (battle.WaveWaitTicks == 0 || battle.Speed == 0) return;
            int seconds = (int)(((long)battle.WaveWaitTicks + battle.TickRate - 1) / battle.TickRate);
            if (seconds == _waitSeconds) return;
            _waitSeconds = seconds;
            _status.text = $"第 {battle.Wave} 波已清空   {seconds} 秒后刷怪";
        }

        private void RefreshHud()
        {
            var battle = GameModule.Battle;
            bool active = battle.State == BattleState.Running;
            if (!active) _cooldownTenths = -1;
            bool waves = battle.IsWaveMode;
            bool control = waves && active && !battle.IsReplay && battle.Speed > 0;
            if (!control) ReleaseStick();
            _itemTouch.SetActive(waves && active && !battle.IsReplay);
            _blast.gameObject.SetActive(waves && active);
            _replay.gameObject.SetActive(waves && battle.State == BattleState.Finished && battle.LastReplay != null);
            _modeLabel.text = waves ? "切换自动单挑" : "切换波次战斗";
            _pause.interactable = active;
            _speed.interactable = active && battle.Speed > 0;
            _pauseLabel.text = active && battle.Speed == 0 ? "继续" : "暂停";
            _speedLabel.text = $"{battle.ResumeSpeed} 倍速";
            _status.text = battle.State switch
            {
                BattleState.Loading => "准备中",
                BattleState.Failed => "加载失败，请重新开局",
                BattleState.Finished when battle.Result == DuelResult.Victory => "胜利",
                BattleState.Finished when battle.Result == DuelResult.Defeat => "战败",
                BattleState.Finished => "时间到 · 平局",
                BattleState.Running when battle.Speed == 0 => "已暂停",
                BattleState.Running when waves => $"{(battle.IsReplay ? "回放  " : "")}第 {battle.Wave} / {battle.WaveCount} 波    剩余 {battle.LivingEnemies}    击败 {battle.Kills}",
                BattleState.Running => "自动战斗",
                _ => "战斗已结束"
            };
            if (waves && battle.State == BattleState.Finished)
                _status.text += $"    第 {battle.Wave} 波    击败 {battle.Kills}";
            _waitSeconds = -1;
            if (waves && active) UpdateTimers(battle);
            _goTopInfo.SetActive(active || battle.State == BattleState.Finished);
            _itemMonsterInfo.SetActive(battle.Monster.MaxHealth > 0);
            UpdateHealth(_heroHp, _heroValue, "英雄", battle.Hero);
            UpdateHealth(_monsterHp, _monsterValue, waves ? "最近目标" : "怪物", battle.Monster);
        }

        private static void UpdateHealth(Slider bar, Text label, string name, DuelFighter fighter)
        {
            if (fighter.MaxHealth == 0) return;
            bar.SetValueWithoutNotify((float)fighter.Health / fighter.MaxHealth);
            label.text = fighter.Shield > 0
                ? $"{name}  {fighter.Health}/{fighter.MaxHealth}  护盾 {fighter.Shield}"
                : $"{name}   {fighter.Health} / {fighter.MaxHealth}";
        }

    }
}
