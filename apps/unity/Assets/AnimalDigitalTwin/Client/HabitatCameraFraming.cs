using System.Collections.Generic;
using UnityEngine;

namespace AnimalTwin
{
    public readonly struct PetCameraTarget
    {
        public readonly string Id;
        public readonly Vector2 Feet;
        public readonly bool Away;
        public PetCameraTarget(string id, Vector2 feet, bool away = false) { Id = id; Feet = feet; Away = away; }
    }

    public readonly struct HabitatShot
    {
        public readonly Vector2 Center;
        public readonly float HalfHeight;
        public readonly int Count;
        public readonly string Anchor;
        public HabitatShot(Vector2 center, float size, int count, string anchor)
        { Center = center; HalfHeight = size; Count = count; Anchor = anchor; }
    }

    public sealed class HabitatCameraFraming
    {
        HashSet<string> previous = new HashSet<string>(), included = new HashSet<string>();
        string previousAnchor;
        public void Reset() { previous.Clear(); previousAnchor = null; }

        public static float OverviewSize(Vector2 map, float aspect) => Mathf.Max(map.y * .5f, map.x * .5f / aspect);
        public static Vector2 ClampCenter(Vector2 center, Vector2 map, float size, float aspect)
        {
            float x = Mathf.Max(0, map.x * .5f - size * aspect);
            float y = Mathf.Max(0, map.y * .5f - size);
            return new Vector2(Mathf.Clamp(center.x, -x, x), Mathf.Clamp(center.y, -y, y));
        }

        public HabitatShot Frame(IReadOnlyList<PetCameraTarget> pets, string selected, bool focusOnly,
            Vector2 viewport, Vector2 map)
        {
            float aspect = Mathf.Max(1, viewport.x) / Mathf.Max(1, viewport.y);
            float overview = OverviewSize(map, aspect);
            int anchor = -1;
            for (int i = 0; i < pets.Count; i++)
            {
                var pet = pets[i];
                if (pet.Id == selected && (focusOnly || !pet.Away)) { anchor = i; break; }
                if (anchor < 0 && !pet.Away) anchor = i;
            }
            if (anchor < 0)
            {
                Reset();
                return new HabitatShot(Vector2.zero, overview, 0, null);
            }
            var subject = pets[anchor];
            if (previousAnchor != subject.Id) previous.Clear();
            previousAnchor = subject.Id;
            included.Clear(); included.Add(subject.Id);
            Vector2 min = subject.Feet, max = min;
            float close = Mathf.Min(overview, Mathf.Clamp(viewport.y / 260f, 1.8f, 3.65f));
            if (!focusOnly)
            {
                // Keep current companions first. A far third pet cannot widen the shot indefinitely.
                for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < pets.Count; i++)
                {
                    var other = pets[i];
                    if (i == anchor || other.Away) continue;
                    bool staying = previous.Contains(other.Id);
                    if (staying != (pass == 0)) continue;
                    var lo = Vector2.Min(min, other.Feet); var hi = Vector2.Max(max, other.Feet);
                    var span = hi - lo;
                    float maxSize = close * (staying ? 1.26f : 1.12f);
                    // The available pixels and the minimum readable pet size set the normal
                    // grouping limit. Only ultrawide windows can reach the panorama cap.
                    if (span.x > (staying ? 13.5f : 11.5f) ||
                        (span.x + 2f) / aspect > maxSize * 2 || span.y + 1.8f > maxSize * 2) continue;
                    min = lo; max = hi; included.Add(other.Id);
                }
            }
            var extent = max - min;
            float size = Mathf.Min(overview, Mathf.Max(close, Mathf.Max((extent.x + 2f) / aspect, extent.y + 1.8f) * .5f));
            var center = ClampCenter((min + max) * .5f + Vector2.up * .36f, map, size, aspect);
            var swap = previous; previous = included; included = swap;
            return new HabitatShot(center, size, subject.Away ? 0 : previous.Count, subject.Id);
        }
    }
}
