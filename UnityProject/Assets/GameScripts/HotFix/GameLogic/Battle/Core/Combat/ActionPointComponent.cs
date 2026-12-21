using System.Collections.Generic;
using System;
using System.ComponentModel;

namespace EGamePlay.Combat
{
    /// <summary>
    /// 行动点，一次战斗行动<see cref="IActionExecute"/>会触发战斗实体一系列的行动点<see cref="ActionPoint"/>
    /// </summary>
    public interface IActionPointObserver
    {
        void OnTrigger(Entity source);
    }

    public sealed class ActionPoint
    {
        private readonly List<Action<Entity>> listeners = new List<Action<Entity>>();
        private readonly List<IActionPointObserver> observers = new List<IActionPointObserver>();
        private int depth;
        private bool dirty;
        private int listenerLimit, observerLimit;

        public void AddListener(Action<Entity> action) => listeners.Add(action);
        public void AddObserver(IActionPointObserver observer) => observers.Add(observer);
        public void RemoveListener(Action<Entity> action) => Remove(listeners, action);
        public void RemoveObserver(IActionPointObserver observer) => Remove(observers, observer);

        private void Remove<T>(List<T> items, T value) where T : class
        {
            int index = items.IndexOf(value);
            if (index < 0) return;
            if (depth == 0) items.RemoveAt(index);
            else
            {
                items[index] = null;
                dirty = true;
            }
        }

        internal void BeginDispatch()
        {
            if (depth++ == 0)
            {
                listenerLimit = listeners.Count;
                observerLimit = observers.Count;
            }
        }

        internal void EndDispatch()
        {
            if (--depth != 0 || !dirty) return;
            listeners.RemoveAll(x => x == null);
            observers.RemoveAll(x => x == null);
            dirty = false;
        }

        public void TriggerAllObservers(Entity source)
        {
            var world = source.World;
            if (!world.EnterDispatch()) return;
            BeginDispatch();
            try
            {
                for (int i = listenerLimit - 1; i >= 0; i--)
                {
                    try { listeners[i]?.Invoke(source); }
                    catch (Exception e) { world.ErrorLog(e); }
                }
                for (int i = observerLimit - 1; i >= 0; i--)
                {
                    try { observers[i]?.OnTrigger(source); }
                    catch (Exception e) { world.ErrorLog(e); }
                }
            }
            finally
            {
                world.LeaveDispatch();
                EndDispatch();
            }
        }
    }

    [Flags]
    [Description("行动点类型")]
    public enum ActionPointType
    {
        [Description("（空）")]
        None = 0,

        [Description("造成伤害前")]
        PreCauseDamage = 1 << 1,
        [Description("承受伤害前")]
        PreReceiveDamage = 1 << 2,

        [Description("造成伤害后")]
        PostCauseDamage = 1 << 3,
        [Description("承受伤害后")]
        PostReceiveDamage = 1 << 4,

        [Description("给予治疗后")]
        PostGiveCure = 1 << 5,
        [Description("接受治疗后")]
        PostReceiveCure = 1 << 6,

        [Description("赋给技能效果")]
        AssignEffect = 1 << 7,
        [Description("接受技能效果")]
        ReceiveEffect = 1 << 8,

        [Description("赋加状态后")]
        PostGiveStatus = 1 << 9,
        [Description("承受状态后")]
        PostReceiveStatus = 1 << 10,

        [Description("给予普攻前")]
        PreGiveAttack = 1 << 11,
        [Description("给予普攻后")]
        PostGiveAttack = 1 << 12,

        [Description("遭受普攻前")]
        PreReceiveAttack = 1 << 13,
        [Description("遭受普攻后")]
        PostReceiveAttack = 1 << 14,

        [Description("起跳前")]
        PreJumpTo = 1 << 15,
        [Description("起跳后")]
        PostJumpTo = 1 << 16,

        [Description("施法前")]
        PreSpell = 1 << 17,
        [Description("施法后")]
        PostSpell = 1 << 18,

        [Description("赋给普攻效果前")]
        PreGiveAttackEffect = 1 << 19,
        [Description("赋给普攻效果后")]
        PostGiveAttackEffect = 1 << 20,
        [Description("承受普攻效果前")]
        PreReceiveAttackEffect = 1 << 21,
        [Description("承受普攻效果后")]
        PostReceiveAttackEffect = 1 << 22,

        Max,
    }

    /// <summary>
    /// 行动点管理器，在这里管理一个战斗实体所有行动点的添加监听、移除监听、触发流程
    /// </summary>
    public sealed class ActionPointComponent : Component
    {
        // Indexed iteration permits registering new kinds of passive in a callback.
        private readonly List<KeyValuePair<ActionPointType, ActionPoint>> points = new List<KeyValuePair<ActionPointType, ActionPoint>>();

        public ActionPoint GetActionPoint(ActionPointType key)
        {
            foreach (var pair in points)
                if (pair.Key == key) return pair.Value;
            return null;
        }

        private ActionPoint Ensure(ActionPointType key)
        {
            var point = GetActionPoint(key);
            if (point != null) return point;
            point = new ActionPoint();
            points.Add(new KeyValuePair<ActionPointType, ActionPoint>(key, point));
            return point;
        }

        public void AddListener(ActionPointType key, Action<Entity> action) => Ensure(key).AddListener(action);
        public void RemoveListener(ActionPointType key, Action<Entity> action) => GetActionPoint(key)?.RemoveListener(action);
        public void AddObserver(ActionPointType key, IActionPointObserver action) => Ensure(key).AddObserver(action);
        public void RemoveObserver(ActionPointType key, IActionPointObserver action) => GetActionPoint(key)?.RemoveObserver(action);

        public void TriggerActionPoint(ActionPointType key, Entity source)
        {
            int count = points.Count;
            if (count == 0) return;
            // Freeze every matching flag group before any one callback mutates another.
            for (int i = 0; i < count; i++)
                if ((points[i].Key & key) == key) points[i].Value.BeginDispatch();
            try
            {
                for (int i = 0; i < count && !IsDisposed; i++)
                {
                    var pair = points[i];
                    if ((pair.Key & key) == key) pair.Value.TriggerAllObservers(source);
                }
            }
            finally
            {
                for (int i = 0; i < count; i++)
                    if ((points[i].Key & key) == key) points[i].Value.EndDispatch();
            }
        }
    }
}
