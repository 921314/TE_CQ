using System;

namespace EGamePlay.Combat
{
    public sealed class EntityDeadEvent
    {
        public Entity DeadEntity;
    }

    // Shared by the 2.0 scene actors and independent simulations.
    public class BattleActor : Entity
    {
        public BattleViewBuffer Views { get; internal set; }
        public BattleLoop Battle { get; internal set; }
        internal bool Unregistered;
        public bool Dead { get; private set; }
        public bool Alive => !IsDisposed && !Dead && !Unregistered && !CurrentHealth.CheckDead();
        public int Team { get; private set; }
        public int Shield { get; set; }
        public int ControlMask { get; set; }
        public BattlePoint Point { get; internal set; }
        public BattlePoint PreviousPoint { get; internal set; }
        public int Radius { get; internal set; }
        public int MovementPerTick { get; internal set; }
        public int AttackRange { get; internal set; }
        internal BattlePoint Destination;
        public bool Moving { get; internal set; }
        internal int SpatialIndex = -1;
        internal int NextInCell;
        public void SetTeam(int team) => Team = team;
        public override void OnDestroy()
        {
            Battle?.Unregister(this);
            Views = null;
            Battle = null;
        }

        internal bool MarkDead()
        {
            if (Dead || IsDisposed || !CurrentHealth.CheckDead()) return false;
            Dead = true;
            return true;
        }
        public HealthPointComponent CurrentHealth { get; private set; }
        public AttributeComponent Attributes { get; private set; }

        public override void Awake()
        {
            Attributes = AddComponent<AttributeComponent>();
            Attributes.InitializeCharacter();
            AddComponent<ActionPointComponent>();
            CurrentHealth = AddComponent<HealthPointComponent>();
            CurrentHealth.HealthPointNumeric = Attributes.HealthPoint;
            CurrentHealth.HealthPointMaxNumeric = Attributes.HealthPointMax;
            CurrentHealth.Reset();
        }

        public void ListenActionPoint(ActionPointType point, Action<Entity> listener)
        {
            GetComponent<ActionPointComponent>().AddListener(point, listener);
        }

        public SubscribeSubject ListenActionPoint(ActionPointType point, Action<Entity> listener, Entity lifetime)
        {
            if (listener == null || IsDisposed || lifetime == null || lifetime.IsDisposed || lifetime.World != World)
                throw new ArgumentException("Invalid listener lifetime.", nameof(lifetime));
            var handle = AddChild<SubscribeSubject>();
            Action<Entity> bound = value => listener(value);
            ListenActionPoint(point, bound);
            SubscribeSubject guard = null;
            if (lifetime != this)
            {
                guard = lifetime.AddChild<SubscribeSubject>();
                guard.Detach = _ => handle.Dispose();
            }
            handle.Detach = _ =>
            {
                UnListenActionPoint(point, bound);
                guard?.Dispose();
            };
            return handle;
        }

        public void UnListenActionPoint(ActionPointType point, Action<Entity> listener)
        {
            GetComponent<ActionPointComponent>()?.RemoveListener(point, listener);
        }

        public void TriggerActionPoint(ActionPointType point, Entity action)
        {
            GetComponent<ActionPointComponent>()?.TriggerActionPoint(point, action);
        }
    }
}
