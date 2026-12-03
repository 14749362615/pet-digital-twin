using System.Collections.Generic;
using UnityEngine;

namespace AnimalTwin
{
    public readonly struct PetCameraTarget
    {
        public readonly string Id;
        public readonly Vector2 Feet;
        public readonly Rect Body;
        public readonly bool Away;

        public PetCameraTarget(string id, Vector2 feet, Rect footprint, bool away = false)
        {
            Id = id; Feet = feet; Away = away;
            Body = new Rect(feet + footprint.position, footprint.size);
        }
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
        const float SideSpace = .52f, FloorSpace = .60f, HeadSpace = .84f;
        HashSet<string> previous = new HashSet<string>(), included = new HashSet<string>();
        string previousAnchor;
        public void Reset() { previous.Clear(); previousAnchor = null; }

        // A sustained neutral pose determines framing for the pet's entire session.
        // Sitting, breathing, eating, turning and individual jump frames never resample the lens.
        public static Rect StableFootprint(IReadOnlyList<ClipDefinition> library, float scale)
        {
            var widths = new List<float>(); var tops = new List<float>(); var bottoms = new List<float>();
            if (library != null)
            foreach (var clip in library)
            {
                if (clip == null || (clip.actionId != "idle" && clip.actionId != "walk") || clip.pixelsPerUnit < 1 ||
                    clip.frames == null || clip.frames.Length != clip.frameCount || clip.frameCount > 256) continue;
                float pivotX = clip.pivotX * clip.frameWidth, pivotY = (1 - clip.pivotY) * clip.frameHeight;
                foreach (var f in clip.frames)
                {
                    if (f == null || f.x < 0 || f.y < 0 || f.width < 1 || f.height < 1 ||
                        f.x > clip.frameWidth - f.width || f.y > clip.frameHeight - f.height) continue;
                    widths.Add(Mathf.Max(pivotX - f.x, f.x + f.width - pivotX) / clip.pixelsPerUnit);
                    tops.Add((pivotY - f.y) / clip.pixelsPerUnit);
                    bottoms.Add((f.y + f.height - pivotY) / clip.pixelsPerUnit);
                }
            }
            // Ignore occasional ground artifacts or isolated extreme poses. Older manifests
            // without per-frame bounds use the neutral proportions of the normalized 128px art.
            float halfWidth = RobustExtent(widths, .43f, .20f, .65f) * scale;
            float top = RobustExtent(tops, .78f, .35f, 1.10f) * scale;
            float below = RobustExtent(bottoms, .02f, .02f, .18f) * scale;
            return Rect.MinMaxRect(-halfWidth, -below, halfWidth, top);
        }
        static float RobustExtent(List<float> samples, float fallback, float low, float high)
        {
            if (samples.Count == 0) return fallback;
            samples.Sort();
            int index = Mathf.FloorToInt((samples.Count - 1) * .9f);
            return Mathf.Clamp(samples[index], low, high);
        }
        public static float OverviewSize(Vector2 map, float aspect) => Mathf.Max(map.y * .5f, map.x * .5f / aspect);
        public static Vector2 ClampCenter(Vector2 center, Vector2 map, float size, float aspect)
        {
            float x = Mathf.Max(0, map.x * .5f - size * aspect);
            float y = Mathf.Max(0, map.y * .5f - size);
            return new Vector2(Mathf.Clamp(center.x, -x, x), Mathf.Clamp(center.y, -y, y));
        }

        static float RequiredSize(Vector2 lo, Vector2 hi, float aspect)
        {
            Vector2 span = hi - lo;
            return .5f * Mathf.Max((span.x + 2 * SideSpace) / aspect, span.y + FloorSpace + HeadSpace);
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
            Vector2 min = subject.Body.min, max = subject.Body.max;
            // At ordinary desktop sizes the viewport provides about 124 pixels per world unit.
            // Its common scale preserves the pet's real size relationship while leaving room visible.
            float close = Mathf.Min(overview, Mathf.Clamp(viewport.y / 248f, 1.85f, 3.85f));
            if (!focusOnly)
            {
                for (int pass = 0; pass < 2; pass++)
                for (int i = 0; i < pets.Count; i++)
                {
                    var other = pets[i];
                    if (i == anchor || other.Away) continue;
                    bool staying = previous.Contains(other.Id);
                    if (staying != (pass == 0)) continue;
                    var lo = Vector2.Min(min, other.Body.min); var hi = Vector2.Max(max, other.Body.max);
                    // Different join/leave thresholds prevent zoom flicker at the edge of a group.
                    if (hi.x - lo.x > (staying ? 14.6f : 12.6f) ||
                        RequiredSize(lo, hi, aspect) > close * (staying ? 1.25f : 1.10f)) continue;
                    min = lo; max = hi; included.Add(other.Id);
                }
            }
            float size = Mathf.Max(close, RequiredSize(min, max, aspect));
            var center = ClampCenter((min + max) * .5f + Vector2.up * ((HeadSpace - FloorSpace) * .5f), map, size, aspect);
            // Feet stay on the walkable map, but an enlarged body can extend past the
            // scenery. Move only as far past the usual pan limit as visibility requires.
            float halfWidth = size * aspect;
            center.x = Mathf.Clamp(center.x, max.x + SideSpace - halfWidth, min.x - SideSpace + halfWidth);
            center.y = Mathf.Clamp(center.y, max.y + HeadSpace - size, min.y - FloorSpace + size);
            var swap = previous; previous = included; included = swap;
            return new HabitatShot(center, size, subject.Away ? 0 : previous.Count, subject.Id);
        }
    }
}
