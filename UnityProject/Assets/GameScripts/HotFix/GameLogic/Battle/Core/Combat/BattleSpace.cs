using System;
using System.Collections.Generic;

namespace EGamePlay.Combat
{
    // All distances are integer centimetres in the ground plane.
    [Serializable]
    public struct BattlePoint
    {
        public int X, Y;
        public BattlePoint(int x, int y) { X = x; Y = y; }

        public long DistanceSquared(BattlePoint other)
        {
            long dx = (long)X - other.X, dy = (long)Y - other.Y;
            return dx * dx + dy * dy;
        }

        public BattlePoint Towards(BattlePoint end, int distance)
        {
            double length = Math.Sqrt(DistanceSquared(end));
            if (length <= distance) return end;
            double scale = distance / length;
            return new BattlePoint(X + (int)Math.Round((end.X - X) * scale),
                Y + (int)Math.Round((end.Y - Y) * scale));
        }
    }

    public sealed class BattleSpace
    {
        private const int CellSize = 200;
        // Avoid the default Int64 hash folding x and y onto the same diagonal.
        private sealed class CellComparer : IEqualityComparer<long>
        {
            public bool Equals(long a, long b) => a == b;
            public int GetHashCode(long value) => unchecked((int)(value >> 32) * 73856093 ^ (int)value * 19349663);
        }
        private readonly Dictionary<long, int> heads = new Dictionary<long, int>(new CellComparer());
        private readonly List<BattleActor> actors = new List<BattleActor>();
        private int maxRadius, maxTravel;
        private bool dirty;
        public int Count => actors.Count;
        public long Moves { get; private set; }

        private static int Cell(int x) => x >= 0 ? x / CellSize : (x + 1) / CellSize - 1;
        private static long Key(int x, int y) => ((long)x << 32) | (uint)y;

        internal void Track(BattleActor actor)
        {
            actor.SpatialIndex = actors.Count;
            actors.Add(actor);
            dirty = true;
        }

        public void Place(BattleActor actor, BattlePoint at, int radius = 30, int speed = 0, int range = 0)
        {
            CheckMember(actor);
            if (radius < 0 || speed < 0 || range < 0) throw new ArgumentOutOfRangeException(nameof(radius));
            actor.PreviousPoint = actor.Point = at;
            actor.Radius = radius;
            actor.MovementPerTick = speed;
            actor.AttackRange = range;
            actor.Moving = false;
            dirty = true;
        }

        private void CheckMember(BattleActor actor)
        {
            int index = actor.SpatialIndex;
            if (index < 0 || index >= actors.Count || actors[index] != actor || !actor.Alive)
                throw new InvalidOperationException("Actor is outside this battle space.");
        }

        public void MoveTo(BattleActor actor, BattlePoint destination)
        {
            CheckMember(actor);
            actor.Moving = true;
            actor.Destination = destination;
        }

        public void Stop(BattleActor actor) => actor.Moving = false;

        private static int StepDistance(BattleActor actor) =>
            (int)Math.Clamp(Math.Round((double)actor.MovementPerTick * actor.Attributes.MoveSpeed.Value), 0d, int.MaxValue);

        // A stick supplies a direction and magnitude, not a base-speed waypoint.
        internal void MoveByInput(BattleActor actor, BattlePoint input, int halfWidth, int halfHeight)
        {
            int step = StepDistance(actor);
            long x = actor.Point.X + (long)Math.Round(input.X * (step / 100.0));
            long y = actor.Point.Y + (long)Math.Round(input.Y * (step / 100.0));
            MoveTo(actor, new BattlePoint((int)Math.Clamp(x, -halfWidth, halfWidth),
                (int)Math.Clamp(y, -halfHeight, halfHeight)));
        }

        public BattleActor At(int index) => actors[index];

        public void Line(BattleActor source, BattlePoint end, int width, List<BattleActor> results)
        {
            var start = source.Point;
            long lengthSq = start.DistanceSquared(end);
            var center = new BattlePoint((start.X + end.X) / 2, (start.Y + end.Y) / 2);
            Circle(source, center, (int)Math.Ceiling(Math.Sqrt(lengthSq) / 2) + width + 1, results);
            long dx = end.X - start.X, dy = end.Y - start.Y;
            int kept = 0;
            for (int i = 0; i < results.Count; i++)
            {
                var unit = results[i];
                long vx = unit.Point.X - start.X, vy = unit.Point.Y - start.Y;
                long dot = vx * dx + vy * dy;
                long cross = vx * dy - vy * dx;
                double reach = width * 0.5 + unit.Radius;
                if (lengthSq != 0 && dot >= 0 && dot <= lengthSq && (double)cross * cross <= reach * reach * lengthSq)
                    results[kept++] = unit;
            }
            results.RemoveRange(kept, results.Count - kept);
        }

        internal void BeginStep()
        {
            maxTravel = 0;
            foreach (var actor in actors) actor.PreviousPoint = actor.Point;
        }

        internal void Move()
        {
            foreach (var actor in actors)
            {
                if (!actor.Moving || !actor.Alive || (actor.ControlMask & 2) != 0) continue;
                int step = StepDistance(actor);
                if (step <= 0) continue;
                var next = actor.Point.Towards(actor.Destination, step);
                if (next.DistanceSquared(actor.Destination) == 0) actor.Moving = false;
                if (actor.Point.DistanceSquared(next) == 0) continue;
                actor.Point = next;
                maxTravel = Math.Max(maxTravel, step + 1);
                Moves++;
                dirty = true;
                actor.Views?.Record(actor);
            }
        }

        internal void RemoveDead()
        {
            for (int i = actors.Count - 1; i >= 0; i--)
            {
                var actor = actors[i];
                if (!actor.Unregistered && !actor.IsDisposed) continue;
                int last = actors.Count - 1;
                actors[i] = actors[last];
                actors[i].SpatialIndex = i;
                actors.RemoveAt(last);
                actor.SpatialIndex = -1;
                dirty = true;
            }
        }

        internal void Clear()
        {
            actors.Clear();
            heads.Clear();
        }

        private void Rebuild()
        {
            if (!dirty) return;
            maxRadius = 0;
            heads.Clear();
            for (int i = 0; i < actors.Count; i++)
            {
                var unit = actors[i];
                var key = Key(Cell(unit.Point.X), Cell(unit.Point.Y));
                unit.NextInCell = heads.TryGetValue(key, out int head) ? head : -1;
                heads[key] = i;
                maxRadius = Math.Max(maxRadius, unit.Radius);
            }
            dirty = false;
        }

        // For each query the caller supplies a reusable list, including nested passive queries.
        public void Circle(BattleActor source, BattlePoint center, int radius, List<BattleActor> results)
        {
            Rebuild();
            results.Clear();
            int reach = radius + maxRadius;
            for (int x = Cell(center.X - reach); x <= Cell(center.X + reach); x++)
            for (int y = Cell(center.Y - reach); y <= Cell(center.Y + reach); y++)
            {
                if (!heads.TryGetValue(Key(x, y), out int head)) continue;
                for (int i = head; i >= 0; i = actors[i].NextInCell)
                {
                    var unit = actors[i];
                    if (!Enemy(source, unit)) continue;
                    long limit = radius + unit.Radius;
                    if (unit.Point.DistanceSquared(center) <= limit * limit) results.Add(unit);
                }
            }
        }

        private static bool Enemy(BattleActor source, BattleActor unit) =>
            unit != source && (source.Team == 0 || source.Team != unit.Team) && unit.Alive;

        public BattleActor Nearest(BattleActor source, int range, List<BattleActor> scratch)
        {
            Circle(source, source.Point, range, scratch);
            BattleActor nearest = null;
            long best = long.MaxValue;
            foreach (var other in scratch)
            {
                long distance = source.Point.DistanceSquared(other.Point);
                if (distance < best || (distance == best && other.Id < nearest.Id))
                {
                    nearest = other;
                    best = distance;
                }
            }
            return nearest;
        }

        // Continuous circle-circle collision, using relative motion to include crossing targets.
        public BattleActor Sweep(BattleActor source, BattlePoint start, BattlePoint end, int radius,
            HashSet<long> excluded)
        {
            Rebuild();
            int expand = radius + maxRadius + maxTravel;
            int minX = Cell(Math.Min(start.X, end.X) - expand);
            int maxX = Cell(Math.Max(start.X, end.X) + expand);
            int minY = Cell(Math.Min(start.Y, end.Y) - expand);
            int maxY = Cell(Math.Max(start.Y, end.Y) + expand);
            BattleActor first = null;
            double best = 1;
            for (int x = minX; x <= maxX; x++)
            for (int y = minY; y <= maxY; y++)
            {
                if (!heads.TryGetValue(Key(x, y), out int head)) continue;
                for (int i = head; i >= 0; i = actors[i].NextInCell)
                {
                    var unit = actors[i];
                    if (!Enemy(source, unit) || (excluded != null && excluded.Contains(unit.Id))) continue;
                    var from = unit.PreviousPoint;
                    double ox = start.X - from.X, oy = start.Y - from.Y;
                    double dx = end.X - start.X - (unit.Point.X - from.X);
                    double dy = end.Y - start.Y - (unit.Point.Y - from.Y);
                    double r = radius + unit.Radius;
                    double c = ox * ox + oy * oy - r * r;
                    double t = 0;
                    if (c > 0)
                    {
                        double a = dx * dx + dy * dy, b = ox * dx + oy * dy;
                        double discriminant = b * b - a * c;
                        if (a == 0 || b >= 0 || discriminant < 0) continue;
                        t = (-b - Math.Sqrt(discriminant)) / a;
                    }
                    if (t > best || (t == best && first != null && first.Id < unit.Id)) continue;
                    first = unit;
                    best = t;
                }
            }
            return first;
        }
    }
}
