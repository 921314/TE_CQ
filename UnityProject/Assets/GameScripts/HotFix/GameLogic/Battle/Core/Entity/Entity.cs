using System;
using System.Collections.Generic;

namespace EGamePlay
{
    public abstract partial class Entity
    {
        public long Id { get; set; }
        private string name;
        public string Name
        {
            get => name;
            set
            {
                name = value;
                View?.OnNameChanged(name);
            }
        }
        public long InstanceId { get; set; }
        private Entity parent;
        private bool destroying;
        internal bool Destroying => destroying;
        internal int WorldSlot = -1;
        private int childSlot, typeSlot;
        public Entity Parent { get { return parent; } }
        public bool IsDisposed { get { return InstanceId == 0; } }
        public List<Entity> Children { get; private set; } = new List<Entity>();
        public Dictionary<long, Entity> Id2Children { get; private set; } = new Dictionary<long, Entity>();
        public Dictionary<Type, List<Entity>> Type2Children { get; private set; } = new Dictionary<Type, List<Entity>>();
        public Dictionary<Type, Component> Components { get; set; } = new Dictionary<Type, Component>();
        //public Action<Component> OnAddComponentAction { get; set; }
        //public Action<Component> OnRemoveComponentAction { get; set; }
        //public Action<string> OnNameChangedAction { get; set; }
        //public Action<Entity> OnAddChildAction { get; set; }
        //public Action<Entity> OnRemoveChildAction { get; set; }


        public ECSNode World { get; internal set; }
        internal IEntityView View { get; set; }

        public virtual void Awake()
        {

        }

        public virtual void Awake(object initData)
        {

        }

        public virtual void Start()
        {

        }

        public virtual void Start(object initData)
        {

        }

        public virtual void OnSetParent(Entity preParent, Entity nowParent)
        {

        }

        public virtual void Update()
        {

        }

        public virtual void FixedUpdate()
        {

        }

        public virtual void OnDestroy()
        {

        }

        private void Dispose()
        {
            if (EnableLog) World.DebugLog?.Invoke($"{GetType().Name}->Dispose");
            if (Children.Count > 0)
            {
                while (Children.Count != 0)
                {
                    var child = Children[Children.Count - 1];
                    if (child.destroying || child.IsDisposed) RemoveChild(child);
                    else Destroy(child);
                    if (Children.Count != 0 && Children[Children.Count - 1] == child)
                    {
                        Children.RemoveAt(Children.Count - 1);
                        World.ErrorLog(new InvalidOperationException($"Orphaned child index {child.Id} during teardown."));
                    }
                }
            }
            Id2Children.Clear();
            Type2Children.Clear();
            if (this == World) World.DestroyDetached();

            Parent?.RemoveChild(this);
            foreach (var component in Components.Values)
            {
                Component.Destroy(component);
            }
            Components.Clear();
            parent = null;
            InstanceId = 0;
            View = null;
            if (WorldSlot >= 0 && World.Entities.TryGetValue(GetType(), out var entities))
            {
                int last = entities.Count - 1;
                var replacement = entities[last];
                entities[WorldSlot] = replacement;
                replacement.WorldSlot = WorldSlot;
                entities.RemoveAt(last);
                WorldSlot = -1;
            }
        }

        #region 组件
        public T GetParent<T>() where T : Entity
        {
            return parent as T;
        }

        public T As<T>() where T : class
        {
            return this as T;
        }

        public bool As<T>(out T entity) where T : Entity
        {
            entity = this as T;
            return entity != null;
        }

        public T AddComponent<T>() where T : Component => InitializeComponent<T>(null, false);

        public T AddComponent<T>(object initData) where T : Component => InitializeComponent<T>(initData, true);

        private T InitializeComponent<T>(object initData, bool hasData) where T : Component
        {
            if (IsDisposed || destroying) throw new ObjectDisposedException(GetType().Name);
            var component = Activator.CreateInstance<T>();
            component.Entity = this;
            component.IsDisposed = false;
            Components.Add(typeof(T), component);
            World.AllComponents.Add(component);
            bool notified = false;
            try
            {
                if (EnableLog) World.DebugLog?.Invoke($"{GetType().Name}->AddComponent, {typeof(T).Name}");
                if (hasData) component.Awake(initData);
                else component.Awake();
                if (component.IsDisposed) throw new ObjectDisposedException(typeof(T).Name);
                if (hasData) component.Setup(initData);
                else component.Setup();
                if (component.IsDisposed) throw new ObjectDisposedException(typeof(T).Name);
                notified = View != null;
                View?.OnAddComponent(component);
                if (component.IsDisposed) throw new ObjectDisposedException(typeof(T).Name);
                component.Enable = component.DefaultEnable;
                if (component.IsDisposed) throw new ObjectDisposedException(typeof(T).Name);
                return component;
            }
            catch
            {
                if (Components.TryGetValue(typeof(T), out var current) && current == component)
                {
                    Components.Remove(typeof(T));
                    Component.Destroy(component);
                    if (notified)
                    {
                        try { View?.OnRemoveComponent(component); }
                        catch (Exception error) { World.ErrorLog(error); }
                    }
                }
                throw;
            }
        }

        public T Add<T>() where T : Component
        {
            return AddComponent<T>();
        }

        public T Add<T>(object initData) where T : Component
        {
            return AddComponent<T>(initData);
        }

        public void RemoveComponent<T>() where T : Component
        {
            if (destroying || !Components.TryGetValue(typeof(T), out var component) || component.IsDisposed) return;
            Component.Destroy(component);
            Components.Remove(typeof(T));
            View?.OnRemoveComponent(component);
            //OnRemoveComponentAction?.Invoke((component));
        }

        public T GetComponent<T>() where T : Component
        {
            if (Components.TryGetValue(typeof(T), out var component))
            {
                return component as T;
            }
            return null;
        }

        public bool HasComponent<T>() where T : Component
        {
            return Components.TryGetValue(typeof(T), out var component);
        }

        public Component GetComponent(Type componentType)
        {
            if (this.Components.TryGetValue(componentType, out var component))
            {
                return component;
            }
            return null;
        }

        //public T GetComponent<T>() where T : Component
        //{
        //    if (Components.TryGetValue(typeof(T), out var component))
        //    {
        //        return component as T;
        //    }
        //    return null;
        //}

        //public Component Get(Type componentType)
        //{
        //    if (this.Components.TryGetValue(componentType, out var component))
        //    {
        //        return component;
        //    }
        //    return null;
        //}

        public bool TryGet<T>(out T component) where T : Component
        {
            if (Components.TryGetValue(typeof(T), out var c))
            {
                component = c as T;
                return true;
            }
            component = null;
            return false;
        }

        public bool TryGet<T, T1>(out T component, out T1 component1) where T : Component  where T1 : Component
        {
            component = null;
            component1 = null;
            if (Components.TryGetValue(typeof(T), out var c)) component = c as T;
            if (Components.TryGetValue(typeof(T1), out var c1)) component1 = c1 as T1;
            if (component != null && component1 != null) return true;
            return false;
        }

        public bool TryGet<T, T1, T2>(out T component, out T1 component1, out T2 component2) where T : Component where T1 : Component where T2 : Component
        {
            component = null;
            component1 = null;
            component2 = null;
            if (Components.TryGetValue(typeof(T), out var c)) component = c as T;
            if (Components.TryGetValue(typeof(T1), out var c1)) component1 = c1 as T1;
            if (Components.TryGetValue(typeof(T2), out var c2)) component2 = c2 as T2;
            if (component != null && component1 != null && component2 != null) return true;
            return false;
        }
        #endregion

        #region 子实体
        private void LinkChild(Entity child)
        {
            Id2Children.Add(child.Id, child);
            if (!Type2Children.TryGetValue(child.GetType(), out var siblings))
                Type2Children.Add(child.GetType(), siblings = new List<Entity>());
            child.childSlot = Children.Count;
            child.typeSlot = siblings.Count;
            child.parent = this;
            Children.Add(child);
            siblings.Add(child);
        }

        public void SetChild(Entity child)
        {
            if (child.World != World) throw new InvalidOperationException("Cannot reparent across worlds.");
            if (child.Parent == this && Id2Children.TryGetValue(child.Id, out var existing) && existing == child) return;
            if (IsDisposed || destroying || child.IsDisposed || child.destroying)
                throw new ObjectDisposedException(GetType().Name);
            for (Entity node = this; node != null; node = node.Parent)
                if (node == child) throw new InvalidOperationException("Circular entity ownership.");
            if (Id2Children.ContainsKey(child.Id)) throw new ArgumentException("Duplicate child id.", nameof(child));
            var previous = child.Parent;
            previous?.RemoveChild(child);
            LinkChild(child);
            try
            {
                View?.OnAddChild(child);
                if (child.parent == this) child.OnSetParent(previous, this);
            }
            catch
            {
                // A callback may itself destroy or move this child.
                if (child.parent == this)
                {
                    RemoveChild(child);
                    if (previous != null && !previous.IsDisposed && !previous.destroying &&
                        !previous.Id2Children.ContainsKey(child.Id))
                        previous.LinkChild(child);
                }
                throw;
            }
        }

        public void RemoveChild(Entity child)
        {
            if (!Id2Children.TryGetValue(child.Id, out var current) || current != child) return;
            Id2Children.Remove(child.Id);
            var siblings = Type2Children[child.GetType()];
            if (this is ECSNode && this != ECSNode.Instance)
            {
                // Standalone worlds iterate components, not ownership lists.
                Children[child.childSlot] = Children[Children.Count - 1];
                Children[child.childSlot].childSlot = child.childSlot;
                Children.RemoveAt(Children.Count - 1);
                siblings[child.typeSlot] = siblings[siblings.Count - 1];
                siblings[child.typeSlot].typeSlot = child.typeSlot;
                siblings.RemoveAt(siblings.Count - 1);
            }
            else
            {
                RemoveEntity(Children, child);
                RemoveEntity(siblings, child);
            }
            child.parent = null;
            child.childSlot = child.typeSlot = -1;
        }

        // Disposal walks children backwards. Pop the tail without scanning the whole army.
        private static void RemoveEntity(List<Entity> list, Entity entity)
        {
            int last = list.Count - 1;
            if (last >= 0 && list[last] == entity) list.RemoveAt(last);
            else list.Remove(entity);
        }

        public Entity AddChild(Type entityType)
        {
            if (IsDisposed || destroying) throw new ObjectDisposedException(GetType().Name);
            var entity = World.CreateEntity(entityType);
            if (EnableLog) World.DebugLog?.Invoke($"AddChild {this.GetType().Name}, {entityType.Name}={entity.Id}");
            SetupEntity(entity, this);
            return entity;
        }

        public Entity AddChild(Type entityType, object initData)
        {
            if (IsDisposed || destroying) throw new ObjectDisposedException(GetType().Name);
            var entity = World.CreateEntity(entityType);
            if (EnableLog) World.DebugLog?.Invoke($"AddChild {this.GetType().Name}, {entityType.Name}={entity.Id}");
            SetupEntity(entity, this, initData);
            return entity;
        }

        public T AddChild<T>() where T : Entity
        {
            return AddChild(typeof(T)) as T;
        }

        public T AddIdChild<T>(long id) where T : Entity
        {
            if (IsDisposed || destroying) throw new ObjectDisposedException(GetType().Name);
            if (Id2Children.ContainsKey(id)) throw new ArgumentException("Duplicate child id.", nameof(id));
            var entityType = typeof(T);
            var entity = World.CreateEntity(entityType, id);
            if (EnableLog) World.DebugLog?.Invoke($"AddChild {this.GetType().Name}, {entityType.Name}={entity.Id}");
            SetupEntity(entity, this);
            return entity as T;
        }

        public T AddChild<T>(object initData) where T : Entity
        {
            return AddChild(typeof(T), initData) as T;
        }

        public Entity GetIdChild(long id)
        {
            Id2Children.TryGetValue(id, out var entity);
            return entity;
        }

        public T GetIdChild<T>(long id) where T : Entity
        {
            Id2Children.TryGetValue(id, out var entity);
            return entity as T;
        }

        public T GetChild<T>(int index = 0) where T : Entity
        {
            //var childrenComponent = GetComponent<ChildrenComponent>();
            //if (childrenComponent == null)
            //{
            //    return null;
            //}
            if (Type2Children.ContainsKey(typeof(T)) == false)
            {
                return null;
            }
            if (Type2Children[typeof(T)].Count <= index)
            {
                return null;
            }
            return Type2Children[typeof(T)][index] as T;
        }

        public Entity[] GetChildren()
        {
            return Children.ToArray();
        }

        public T[] GetTypeChildren<T>() where T : Entity
        {
            return Type2Children[typeof(T)].ConvertAll(x => x.As<T>()).ToArray();
        }

        public Entity Find(string name)
        {
            foreach (var item in Children)
            {
                if (item.name == name) return item;
            }
            return null;
        }

        public T Find<T>(string name) where T : Entity
        {
            if (Type2Children.TryGetValue(typeof(T), out var chidren))
            {
                foreach (var item in chidren)
                {
                    if (item.name == name) return item as T;
                }
            }
            return null;
        }
        #endregion

        #region 事件
        //public T ExecuteEvent<T>(T TEvent) where T : class
        //{
        //    var eventComponent = GetComponent<EventComponent>();
        //    if (eventComponent == null)
        //    {
        //        return TEvent;
        //    }
        //    eventComponent.Publish(TEvent);
        //    return TEvent;
        //}

        public T Publish<T>(T TEvent) where T : class
        {
            var eventComponent = GetComponent<EventComponent>();
            if (eventComponent == null)
            {
                return TEvent;
            }
            eventComponent.Publish(TEvent);
            return TEvent;
        }

        //public TEvent Publish<TEvent, TParam>(TEvent evnt, TParam param) where TEvent : class
        //{
        //    var eventComponent = GetComponent<EventComponent>();
        //    if (eventComponent == null)
        //    {
        //        return evnt;
        //    }
        //    eventComponent.Publish(evnt);
        //    return evnt;
        //}

        public SubscribeSubject Subscribe<T>(Action<T> action) where T : class
        {
            var eventComponent = GetComponent<EventComponent>();
            if (eventComponent == null)
            {
                eventComponent = AddComponent<EventComponent>();
            }
            return eventComponent.Subscribe(action);
        }

        public SubscribeSubject Subscribe<T>(Action<T> action, Entity disposeWith) where T : class
        {
            var eventComponent = GetComponent<EventComponent>();
            if (eventComponent == null)
            {
                eventComponent = AddComponent<EventComponent>();
            }
            return eventComponent.Subscribe(action).DisposeWith(disposeWith);
        }

        public void UnSubscribe<T>(Action<T> action) where T : class
        {
            var eventComponent = GetComponent<EventComponent>();
            if (eventComponent != null)
            {
                eventComponent.UnSubscribe(action);
            }
        }

        public void FireEvent(string eventType)
        {
            FireEvent(eventType, this);
        }

        public void FireEvent(string eventType, Entity entity)
        {
            var eventComponent = GetComponent<EventComponent>();
            if (eventComponent != null)
            {
                eventComponent.FireEvent(eventType, entity);
            }
        }

        public void OnEvent(string eventType, Action<Entity> action)
        {
            var eventComponent = GetComponent<EventComponent>();
            if (eventComponent == null)
            {
                eventComponent = AddComponent<EventComponent>();
            }
            eventComponent.OnEvent(eventType, action);
        }

        public void OffEvent(string eventType, Action<Entity> action)
        {
            var eventComponent = GetComponent<EventComponent>();
            if (eventComponent != null)
            {
                eventComponent.OffEvent(eventType, action);
            }
        }
        #endregion
    }
}


//public void FireEvent<T>(string eventType, T entity) where T : Entity
//{
//    var eventComponent = GetComponent<EventComponent>();
//    if (eventComponent != null)
//    {
//        eventComponent.FireEvent(eventType, entity);
//    }
//}

//public void OnEvent<T>(string eventType, Action<T> action) where T : Entity
//{
//    var eventComponent = GetComponent<EventComponent>();
//    if (eventComponent == null)
//    {
//        eventComponent = AddComponent<EventComponent>();
//    }
//    eventComponent.OnEvent(eventType, action);
//}

//public void OffEvent<T>(string eventType, Action<T> action) where T : Entity
//{
//    var eventComponent = GetComponent<EventComponent>();
//    if (eventComponent != null)
//    {
//        eventComponent.OffEvent(eventType, action);
//    }
//}
