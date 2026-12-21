using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TEngine;
using UnityEngine;
using Object = UnityEngine.Object;

namespace GameLogic
{
    // ObjectBase owns the instance. AssetsReference releases the prefab on destruction.
    internal sealed class BattleView : ObjectBase
    {
        public Renderer Body => (Renderer)Target;

        public static BattleView Create(string key, Renderer body)
        {
            var view = MemoryPool.Acquire<BattleView>();
            view.Initialize(key, body);
            return view;
        }

        protected override void OnUnspawn()
        {
            if (!Body) return;
            Body.gameObject.SetActive(false);
            Body.SetPropertyBlock(null);
            Body.transform.localScale = Vector3.one;
            Body.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        protected override void Release(bool isShutdown)
        {
            if (Body) Object.Destroy(Body.gameObject);
        }
    }

    internal sealed class BattleViewPool : IDisposable
    {
        private readonly IObjectPoolModule owner = GameModule.ObjectPool;
        private readonly IObjectPool<BattleView> pool;
        private bool disposed;

        public BattleViewPool()
        {
            pool = owner.CreateSingleSpawnObjectPool<BattleView>("BattleViews", 10f, 64, 30f, 0);
        }

        private BattleView Take(string key)
        {
            if (disposed) throw new ObjectDisposedException(nameof(BattleViewPool));
            var view = pool.Spawn(key);
            while (view != null && !view.Body)
            {
                pool.Unspawn(view);
                if (view.Target != null) pool.ReleaseObject(view);
                view = pool.Spawn(key);
            }
            return view;
        }

        public async UniTask<BattleView> Rent(string address, string name, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string key = "actor:" + address;
            var view = Take(key);
            if (view == null)
            {
                var body = await GameModule.Resource.LoadGameObjectAsync(address, null, token);
                if (token.IsCancellationRequested || disposed)
                {
                    if (body) Object.Destroy(body);
                    throw new OperationCanceledException(token);
                }
                if (!body) throw new InvalidOperationException($"Battle prefab '{address}' could not be loaded.");
                if (!body.TryGetComponent<Renderer>(out var renderer))
                {
                    Object.Destroy(body);
                    throw new InvalidOperationException($"Battle prefab '{address}' needs a root Renderer.");
                }
                if (body.TryGetComponent<Collider>(out var collider)) collider.enabled = false;
                if (address == "Cube") renderer.sharedMaterial = Canvas.GetDefaultCanvasMaterial();
                view = BattleView.Create(key, renderer);
                pool.Register(view, true);
            }
            view.Body.name = name;
            view.Body.gameObject.SetActive(false);
            return view;
        }

        public BattleView RentBlast()
        {
            const string key = "effect:IceBlast";
            var view = Take(key);
            if (view != null) return view;
            var line = new GameObject("IceBlast").AddComponent<LineRenderer>();
            line.sharedMaterial = Canvas.GetDefaultCanvasMaterial();
            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = 64;
            for (int i = 0; i < line.positionCount; i++)
            {
                float angle = i * Mathf.PI * 2 / line.positionCount;
                line.SetPosition(i, new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0));
            }
            view = BattleView.Create(key, line);
            pool.Register(view, true);
            return view;
        }

        public void Return(BattleView view)
        {
            if (!disposed && view != null && view.Target != null) pool.Unspawn(view);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.DestroyObjectPool(pool);
        }
    }
}
