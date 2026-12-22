using System;
using System.Collections.Generic;

namespace EGamePlay
{
    public sealed class SubscribeSubject : Entity, IDisposable
    {
        internal Delegate Handler;
        internal Action<SubscribeSubject> Detach;

        public SubscribeSubject DisposeWith(Entity owner)
        {
            try
            {
                if (owner == null) throw new ArgumentNullException(nameof(owner));
                if (owner.IsDisposed || owner.World != World)
                    throw new InvalidOperationException("Invalid subscription owner.");
                owner.SetChild(this);
                return this;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose() => Destroy(this);

        public override void OnDestroy()
        {
            Handler = null;
            Detach?.Invoke(this);
            Detach = null;
        }
    }

    public sealed class EventComponent : Component
    {
        public override bool DefaultEnable { get; set; } = false;
        public static bool DebugLog { get; set; }
        private readonly Dictionary<object, Channel> channels = new Dictionary<object, Channel>();

        private sealed class Channel
        {
            private readonly List<SubscribeSubject> entries = new List<SubscribeSubject>();
            private int dispatchDepth;
            private int limit;
            private bool dirty;

            public void Add(SubscribeSubject entry, Delegate callback)
            {
                entry.Handler = callback;
                entry.Detach = Remove;
                entries.Add(entry);
            }

            private void Remove(SubscribeSubject entry)
            {
                if (dispatchDepth == 0) entries.Remove(entry);
                else dirty = true;
            }

            public void Unsubscribe(Delegate callback)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i].Handler != callback) continue;
                    entries[i].Dispose();
                    return;
                }
            }

            public void Dispatch<T>(ECSNode world, T value)
            {
                if (!world.EnterDispatch()) return;
                if (dispatchDepth++ == 0) limit = entries.Count;
                try
                {
                    for (int i = 0; i < limit; i++)
                    {
                        if (!(entries[i].Handler is Action<T> action)) continue;
                        try { action(value); }
                        catch (Exception e) { world.ErrorLog(e); }
                    }
                }
                finally
                {
                    world.LeaveDispatch();
                    if (--dispatchDepth == 0 && dirty)
                    {
                        entries.RemoveAll(e => e.Handler == null);
                        dirty = false;
                    }
                }
            }

            public void Close()
            {
                for (int i = entries.Count - 1; i >= 0; i--) entries[i].Dispose();
            }
        }

        private SubscribeSubject Listen(object key, Delegate action)
        {
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (!channels.TryGetValue(key, out var channel)) channels.Add(key, channel = new Channel());
            var handle = Entity.AddChild<SubscribeSubject>();
            channel.Add(handle, action);
            return handle;
        }

        public new T Publish<T>(T value) where T : class
        {
            if (channels.TryGetValue(typeof(T), out var channel)) channel.Dispatch(Entity.World, value);
            return value;
        }

        public new SubscribeSubject Subscribe<T>(Action<T> action) where T : class => Listen(typeof(T), action);

        public new void UnSubscribe<T>(Action<T> action) where T : class
        {
            if (channels.TryGetValue(typeof(T), out var channel)) channel.Unsubscribe(action);
        }

        public void FireEvent<T>(string eventType, T value) where T : Entity
        {
            if (channels.TryGetValue(eventType, out var channel)) channel.Dispatch(Entity.World, value);
        }

        public void OnEvent<T>(string eventType, Action<T> action) where T : Entity => Listen(eventType, action);

        public void OffEvent<T>(string eventType, Action<T> action) where T : Entity
        {
            if (channels.TryGetValue(eventType, out var channel)) channel.Unsubscribe(action);
        }

        public override void OnDestroy()
        {
            foreach (var channel in channels.Values) channel.Close();
            channels.Clear();
        }
    }
}
