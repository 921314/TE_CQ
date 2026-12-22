using EGamePlay;
using EGamePlay.Combat;

static partial class Checks
{
    private sealed class Node : Entity
    {
        public bool RejectParent;
        public override void OnSetParent(Entity previous, Entity current)
        {
            if (RejectParent) throw new InvalidOperationException("reparent rejected");
        }
    }

    private sealed class BadChild : Entity
    {
        public override void OnSetParent(Entity previous, Entity current) =>
            throw new InvalidOperationException("mount rejected");
    }

    private sealed class Signal { }

    private sealed class RejectingView : IEntityView
    {
        public int Removed;
        public void OnNameChanged(string name) { }
        public void OnAddChild(Entity child) { }
        public void OnAddComponent(Component component)
        {
            if (component is TimedSkillComponent) throw new InvalidOperationException("view rejected");
        }
        public void OnRemoveComponent(Component component) => Removed++;
    }

    private sealed class Listener : Component
    {
        public int Calls;
        public override void Awake() => Subscribe<Signal>(_ => Calls++);
    }

    private sealed class OtherListener : Component { }

    private sealed class Faulty : Component
    {
        public static int Updates, Callbacks;
        private string? failure;
        public override void Awake(object arg)
        {
            failure = (string)arg;
            Subscribe<Signal>(_ => Callbacks++);
            if (failure == "awake")
            {
                Enable = true;
                throw new InvalidOperationException(failure);
            }
        }
        public override void Setup(object arg)
        {
            if (failure == "setup") throw new InvalidOperationException(failure);
        }
        public override void OnEnable()
        {
            if (failure == "enable") throw new InvalidOperationException(failure);
        }
        public override void Update() => Updates++;
    }

    public static void CheckOwnership()
    {
        var root = ECSNode.CreateIsolated(1);
        var original = root.AddChild<Node>();
        try { root.AddChild<BadChild>(); }
        catch (InvalidOperationException e) when (e.Message == "mount rejected") { }
        Require(root.Children.Count == 1 && root.Children[0] == original && root.GetIdChild(original.Id) == original &&
            root.GetChild<BadChild>() == null, "Failed mount corrupted root indexes");
        var child = original.AddChild<Node>();
        child.RejectParent = true;
        try { root.SetChild(child); }
        catch (InvalidOperationException e) when (e.Message == "reparent rejected") { }
        Require(child.Parent == original && original.GetChild<Node>() == child && root.Children.Count == 1 &&
            root.GetChild<Node>() == original, "Reparent rollback");
        original.RemoveChild(child);
        Require(child.Parent == null, "Stale parent after detach");
        Faulty.Updates = Faulty.Callbacks = 0;
        foreach (var phase in new[] { "awake", "setup", "enable" })
        {
            try { original.AddComponent<Faulty>(phase); }
            catch (InvalidOperationException e) when (e.Message == phase) { }
            original.Publish(new Signal());
            root.Tick(.05f);
            Require(!original.HasComponent<Faulty>() && Faulty.Updates == 0 && Faulty.Callbacks == 0 &&
                !root.AllComponents.Any(c => c is Faulty), "Component rollback: " + phase);
        }
        original.AddComponent<Faulty>("ok");
        original.RemoveComponent<Faulty>();
        for (int i = 0; i < 100; i++)
        {
            var listener = original.AddComponent<Listener>();
            original.Publish(new Signal());
            original.RemoveComponent<Listener>();
            original.Publish(new Signal());
            Require(listener.Calls == 1, "Detached component still subscribed");
        }
        int shared = 0;
        Action<Signal> callback = _ => shared++;
        var one = original.AddComponent<Listener>();
        var two = original.AddComponent<OtherListener>();
        one.Subscribe(callback);
        two.Subscribe(callback);
        two.UnSubscribe(callback);
        original.RemoveComponent<OtherListener>();
        original.Publish(new Signal());
        Require(shared == 1, "Unsubscribe removed another component's handler");
        original.RemoveComponent<Listener>();
        try { original.Subscribe(callback, null!); }
        catch (ArgumentNullException) { }
        original.Subscribe<Signal>(_ => original.RemoveComponent<OtherListener>());
        original.AddComponent<OtherListener>().Subscribe(callback);
        original.Publish(new Signal());
        Require(shared == 1, "Removed component called during dispatch");
        Entity.Destroy(root);
        Require(child.IsDisposed && original.IsDisposed && root.Entities.Values.All(list => list.Count == 0),
            "Detached entities survived world exit");

        var host = ECSNode.CreateIsolated(2);
        var owner = host.AddChild<Node>();
        var external = owner.AddChild<BattleActor>();
        var skill = new SkillDefinition { Id = 1, HitDelayTicks = 1, CooldownTicks = 2 };
        var battle = new BattleWorld(2, host: host);
        battle.Attach(external, skill);
        var spawned = battle.Spawn(new ActorStats { MaxHealth = 50 }, skill);
        battle.Dispose();
        battle.Dispose();
        Require(!host.IsDisposed && !owner.IsDisposed && external.Alive && external.Battle == null &&
            !external.HasComponent<TimedSkillComponent>() && spawned.IsDisposed, "Borrowed host lifetime");
        using (var next = new BattleWorld(3, host: host))
        {
            next.Attach(external, skill);
            Require(next.ActiveActors == 1, "Reattach failed");
            external.CurrentHealth.SetDie();
            next.Step();
            Require(external.Dead && !external.IsDisposed && external.Battle == null && next.Space.Count == 0,
                "Dead borrowed actor still belongs to its external owner");
        }
        Entity.Destroy(host);
        var view = new RejectingView();
        var scene = ECSNode.Create(_ => view);
        try
        {
            using var session = new BattleWorld(17, host: scene);
            var actor = scene.AddChild<BattleActor>();
            try { session.Attach(actor, skill); }
            catch (InvalidOperationException e) when (e.Message == "view rejected") { }
            Require(view.Removed == 1 && actor.Battle == null && actor.Alive && session.ActiveActors == 0 &&
                session.Space.Count == 0 && !actor.HasComponent<TimedSkillComponent>(), "Attach view rollback");
            bool refused = false;
            try { using var duplicate = new BattleWorld(18, host: scene); }
            catch (InvalidOperationException) { refused = true; }
            Require(refused, "Two drivers bound to the same host");
        }
        finally { ECSNode.Destroy(); }
        Console.WriteLine("EC ownership: mount, rollback, subscriptions x100, detach, host reuse passed");
    }
}
