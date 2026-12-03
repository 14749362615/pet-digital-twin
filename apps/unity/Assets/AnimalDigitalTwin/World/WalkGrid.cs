using System;
using System.Collections.Generic;
using UnityEngine;

namespace AnimalTwin
{
    // Four-neighbour navigation keeps paths clear of diagonally adjacent obstacles.
    public sealed class WalkGrid
    {
        readonly bool[,] walkable;
        readonly int width, height;
        const float Cell = 0.5f;
        static readonly Vector2Int[] Steps = { Vector2Int.right, Vector2Int.up, Vector2Int.left, Vector2Int.down };
        public WalkGrid(int worldWidth, int worldHeight)
        {
            width = worldWidth * 2; height = worldHeight * 2;
            walkable = new bool[width, height];
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++) walkable[x, y] = x > 0 && y > 0 && x < width - 1 && y < height - 1;
        }
        Vector2Int Index(Vector2 point) => new Vector2Int(
            Mathf.Clamp(Mathf.RoundToInt(point.x / Cell + (width - 1) / 2f), 0, width - 1),
            Mathf.Clamp(Mathf.RoundToInt(point.y / Cell + (height - 1) / 2f), 0, height - 1));
        public Vector2 Center(Vector2Int p) => new Vector2((p.x - (width - 1) / 2f) * Cell, (p.y - (height - 1) / 2f) * Cell);
        bool Inside(Vector2Int p) => p.x >= 0 && p.y >= 0 && p.x < width && p.y < height;
        public bool IsOpen(Vector2 point)
        {
            var cell = Index(point);
            return walkable[cell.x, cell.y] && Mathf.Abs(point.x) < width * Cell / 2 &&
                Mathf.Abs(point.y) < height * Cell / 2;
        }
        public void Block(Rect rect)
        {
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
                if (rect.Contains(Center(new Vector2Int(x, y)))) walkable[x, y] = false;
        }
        public Vector2 Safe(Vector2 p, Predicate<Vector2> hasRoom = null)
        {
            var seed = Index(p);
            if (walkable[seed.x, seed.y] && (hasRoom == null || hasRoom(Center(seed)))) return Center(seed);
            var result = seed;
            float best = float.PositiveInfinity;
            for (int x = 0; x < width; x++)
            for (int y = 0; y < height; y++)
            {
                var at = new Vector2Int(x, y);
                float d = (at - seed).sqrMagnitude;
                if (walkable[x, y] && d < best && (hasRoom == null || hasRoom(Center(at)))) { best = d; result = at; }
            }
            if (float.IsInfinity(best)) throw new InvalidOperationException("Scene has no walkable cells.");
            return Center(result);
        }
        public Vector2 Restore(Vector2 saved, Predicate<Vector2> hasRoom = null)
        {
            var cell = Index(saved);
            return walkable[cell.x, cell.y] && (hasRoom == null || hasRoom(saved)) ? saved : Safe(saved, hasRoom);
        }

        public Queue<Vector2> Path(Vector2 start, Vector2 end, Predicate<Vector2Int> canFace = null,
            Predicate<Vector2> hasRoom = null)
        {
            var last = Index(Safe(end));
            if (hasRoom != null && !hasRoom(Center(last))) return new Queue<Vector2>();
            return NearestPath(start, at => at == Center(last), canFace, hasRoom, out _);
        }
        public Queue<Vector2> NearestPath(Vector2 start, Predicate<Vector2> accepts, Predicate<Vector2Int> canFace,
            Predicate<Vector2> hasRoom, out Vector2? destination)
        {
            var first = Index(Safe(start));
            var open = new Queue<Vector2Int>();
            var previous = new Dictionary<Vector2Int, Vector2Int> { [first] = first };
            open.Enqueue(first);
            destination = null;
            while (open.Count > 0)
            {
                var here = open.Dequeue();
                if (accepts(Center(here)))
                {
                    destination = Center(here);
                    var reverse = new Stack<Vector2>();
                    for (var p = here; p != first; p = previous[p]) reverse.Push(Center(p));
                    return new Queue<Vector2>(reverse);
                }
                foreach (var step in Steps)
                {
                    if (canFace != null && !canFace(step)) continue;
                    var next = here + step;
                    if (!Inside(next) || !walkable[next.x, next.y] || previous.ContainsKey(next)) continue;
                    if (hasRoom != null && !hasRoom(Center(next))) continue;
                    previous.Add(next, here); open.Enqueue(next);
                }
            }
            return new Queue<Vector2>();
        }
    }
}
