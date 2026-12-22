using System;
using System.Collections.Generic;


namespace EGamePlay
{
    public interface IEntityView
    {
        void OnNameChanged(string name);
        void OnAddComponent(Component component);
        void OnRemoveComponent(Component component);
        void OnAddChild(Entity child);
    }

    public sealed class ECSNode : Entity
    {
        public Dictionary<Type, List<Entity>> Entities { get; private set; } = new Dictionary<Type, List<Entity>>();
        public List<Component> AllComponents { get; private set; } = new List<Component>();
        public List<UpdateComponent> UpdateComponents { get; private set; } = new List<UpdateComponent>();
        public static ECSNode Instance { get; private set; }


        public Action<string> DebugLog { get; set; }
        public Action<Exception> ErrorLog { get; set; } = e => System.Console.Error.WriteLine(e);
        public float DeltaTime { get; private set; }
        public float FixedDeltaTime { get; private set; }
        public double ElapsedSeconds { get; private set; }
        public long ElapsedMilliseconds => (long)(ElapsedSeconds * 1000);
        public Random Random { get; }
        private readonly Func<Entity, IEntityView> createView;
        private long nextId;
        private int dispatchDepth;
        internal bool HasBattleDriver { get; set; }
        private bool dirty;
        internal bool EnterDispatch()
        {
            if (dispatchDepth >= 32)
            {
                ErrorLog(new InvalidOperationException("Passive event nesting exceeded 32 levels."));
                return false;
            }
            dispatchDepth++;
            return true;
        }

        internal void LeaveDispatch() => dispatchDepth--;
        internal void ScheduleCompaction() => dirty = true;

        internal void Compact()
        {
            if (!dirty) return;
            AllComponents.RemoveAll(c => c.IsDisposed);
            dirty = false;
        }

        private ECSNode(int seed, Func<Entity, IEntityView> viewFactory)
        {
            World = this;
            Id = InstanceId = ++nextId;
            Random = new Random(seed);
            createView = viewFactory;
        }

        public static ECSNode Create(Func<Entity, IEntityView> viewFactory = null)
        {
            if (Instance == null)
            {
                Instance = new ECSNode(Environment.TickCount, viewFactory);
                try { Instance.View = viewFactory?.Invoke(Instance); }
                catch
                {
                    Destroy();
                    throw;
                }
            }
            return Instance;
        }

        public static ECSNode CreateIsolated(int seed) => new ECSNode(seed, null);

        internal Entity CreateEntity(Type type, long id = 0)
        {
            if (IsDisposed || Destroying) throw new ObjectDisposedException(nameof(ECSNode));
            var entity = (Entity)Activator.CreateInstance(type);
            entity.World = this;
            entity.InstanceId = this == Instance ? IdFactory.NewInstanceId() : ++nextId;
            entity.Id = id == 0 ? entity.InstanceId : id;
            if (!Entities.TryGetValue(type, out var instances))
            {
                instances = new List<Entity>();
                Entities.Add(type, instances);
            }
            entity.WorldSlot = instances.Count;
            instances.Add(entity);
            try
            {
                entity.View = createView?.Invoke(entity);
                return entity;
            }
            catch
            {
                Entity.Destroy(entity);
                throw;
            }
        }

        // RemoveChild detaches ownership without destroying an entity. The world
        // still owns any detached trees when its normal child teardown completes.
        internal void DestroyDetached()
        {
            foreach (var group in Entities.Values)
            {
                if (group.Count == 0) continue;
                foreach (var orphan in group.ToArray())
                    if (orphan.Parent == null) Entity.Destroy(orphan);
            }
        }

        public static void Destroy()
        {
            Entity.Destroy(Instance);
            Instance = null;
        }

        public void Tick(float seconds)
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(ECSNode));
            if (!(seconds > 0) || float.IsInfinity(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            DeltaTime = seconds;
            ElapsedSeconds += seconds;
            Update();
        }

        public void FixedTick(float seconds)
        {
            if (IsDisposed) throw new ObjectDisposedException(nameof(ECSNode));
            if (!(seconds > 0) || float.IsInfinity(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
            FixedDeltaTime = seconds;
            FixedUpdate();
        }

        public override void OnDestroy()
        {
            AllComponents.Clear();
            UpdateComponents.Clear();
        }

        public override void Update()
        {
            if (AllComponents.Count == 0)
            {
                return;
            }
            for (int i = AllComponents.Count - 1; i >= 0; i--)
            {
                var item = AllComponents[i];
                if (item.IsDisposed || item.Disable)
                {
                    continue;
                }
                item.Update();
                if (IsDisposed) return;
            }
            Compact();
        }

        public override void FixedUpdate()
        {
            if (AllComponents.Count == 0)
            {
                return;
            }
            for (int i = AllComponents.Count - 1; i >= 0; i--)
            {
                var item = AllComponents[i];
                if (item.IsDisposed || item.Disable)
                {
                    continue;
                }
                item.FixedUpdate();
                if (IsDisposed) return;
            }
            Compact();
        }
    }
}
