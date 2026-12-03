using System;
using System.Collections.Generic;

namespace AnimalTwin
{
    // Breadth-first search minimizes generated transitions and uses only available clips.
    public static class PoseRouter
    {
        public static List<ClipDefinition> Find(ClipDefinition last, string initialPose,
            ClipDefinition goal, IEnumerable<ClipDefinition> available)
        {
            var queue = new Queue<ClipDefinition>();
            var parent = new Dictionary<ClipDefinition, ClipDefinition>();
            queue.Enqueue(last);
            while (queue.Count > 0)
            {
                var previous = queue.Dequeue();
                string pose = previous == null ? initialPose : previous.endPose;
                foreach (var next in available)
                {
                    if (parent.ContainsKey(next) || next.startPose != pose) continue;
                    if (previous != null && previous.allowedNext != null && previous.allowedNext.Length > 0 &&
                        Array.IndexOf(previous.allowedNext, next.actionId) < 0 && previous != next) continue;
                    if (next != goal && next.loopMode == "loop") continue;
                    parent[next] = previous;
                    if (next == goal)
                    {
                        var result = new List<ClipDefinition> { next };
                        while (previous != null && previous != last)
                        {
                            result.Add(previous);
                            previous = parent[previous];
                        }
                        result.Reverse();
                        return result;
                    }
                    if (next != last) queue.Enqueue(next);
                }
            }
            return null;
        }
    }
}
