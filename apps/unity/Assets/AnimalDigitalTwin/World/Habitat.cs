using System;
using System.Collections.Generic;
using UnityEngine;

namespace AnimalTwin
{
    [Serializable] public sealed class MapObject
    {
        public string kind;
        public float x, y, solidWidth, solidDepth, solidOffsetY;
    }

    [Serializable] public sealed class MapArea { public float x, y, width, height; }

    [Serializable] public sealed class HabitatPoint
    {
        public string id, kind, label, facing;
        public float x, y;
        public Vector2 Position => new Vector2(x, y);
    }

    [Serializable] public sealed class MapDefinition
    {
        public int width, height, seed, pixelsPerUnit;
        public string artDirectory, nightArtwork;
        public MapObject[] objects;
        public MapArea[] blocked;
        public HabitatPoint[] points;
    }

    public sealed class Habitat : MonoBehaviour
    {
        public WalkGrid Grid { get; private set; }
        public int Width { get; private set; }
        public int Height { get; private set; }
        public string SceneId { get; private set; }
        public IReadOnlyList<HabitatPoint> Points { get; private set; } = Array.Empty<HabitatPoint>();
        readonly List<Sprite> owned = new List<Sprite>();
        readonly List<Texture2D> generatedTextures = new List<Texture2D>();
        readonly Dictionary<string, HabitatPoint> pointsById = new Dictionary<string, HabitatPoint>();
        readonly Dictionary<string, string> owners = new Dictionary<string, string>();
        SpriteRenderer nightLayer;
        float nextLightingUpdate;
        public void Load(string scene)
        {
            var source = Resources.Load<TextAsset>("Worlds/" + scene);
            if (!source) throw new ArgumentException("Unknown habitat " + scene);
            var def = JsonUtility.FromJson<MapDefinition>(source.text);
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var child = transform.GetChild(i).gameObject;
                child.SetActive(false); DisposeObject(child);
            }
            DisposeArt();
            owners.Clear(); pointsById.Clear();
            SceneId = scene;
            Width = def.width; Height = def.height; Grid = new WalkGrid(Width, Height);
            bool authored = !string.IsNullOrEmpty(def.artDirectory);
            var ground = authored ? ReadArt(def, "room", Vector2.one * .5f) :
                OwnGenerated(PixelLandscape.Ground(Width, Height, def.seed));
            Place("Ground", Vector2.zero, -2000, ground);
            nightLayer = null;
            if (!string.IsNullOrEmpty(def.nightArtwork))
            {
                nightLayer = Place("Evening light", Vector2.zero, -1999,
                    ReadArt(def, def.nightArtwork, Vector2.one * .5f));
                ApplyLocalLighting(HabitatLocalClock.LocalNow.TimeOfDay);
            }
            foreach (var area in def.blocked ?? Array.Empty<MapArea>())
                Grid.Block(new Rect(area.x, area.y, area.width, area.height));
            var props = new Dictionary<string, Sprite>();
            foreach (var obj in def.objects)
            {
                if (!props.TryGetValue(obj.kind, out var sprite))
                {
                    sprite = authored ? ReadArt(def, obj.kind, new Vector2(.5f, 0)) :
                        OwnGenerated(PixelLandscape.Prop(obj.kind));
                    props.Add(obj.kind, sprite);
                }
                var pos = new Vector2(obj.x, obj.y);
                if (authored)
                {
                    if (obj.solidWidth > 0 && obj.solidDepth > 0)
                        Grid.Block(new Rect(obj.x - obj.solidWidth / 2, obj.y + obj.solidOffsetY,
                            obj.solidWidth, obj.solidDepth));
                }
                else
                {
                    var size = obj.kind == "pond" ? new Vector2(3.2f, 1.7f) :
                        obj.kind == "stone" ? new Vector2(1.25f, .7f) : new Vector2(1.0f, .8f);
                    var center = pos + (obj.kind == "pond" ? Vector2.up * .38f : Vector2.zero);
                    Grid.Block(new Rect(center - size * .5f, size));
                }
                Place(obj.kind, pos, Order(pos.y), sprite);
            }
            Points = def.points ?? Array.Empty<HabitatPoint>();
            foreach (var point in Points)
            {
                if (!Grid.IsOpen(point.Position) || (Grid.Safe(point.Position) - point.Position).sqrMagnitude > .0001f)
                    throw new ArgumentException("Habitat interaction point must be an open cell center: " + point.id);
                pointsById.Add(point.id, point);
            }
        }

        public HabitatPoint FindPoint(string id) =>
            id != null && pointsById.TryGetValue(id, out var point) ? point : null;

        public bool IsAvailable(string petId, string pointId) => !string.IsNullOrEmpty(petId) &&
            FindPoint(pointId) != null && (!owners.TryGetValue(pointId, out var owner) || owner == petId);

        public bool HasReservation(string petId, string pointId) => !string.IsNullOrEmpty(pointId) &&
            owners.TryGetValue(pointId, out var owner) && owner == petId;

        public bool TryReserve(string petId, string pointId)
        {
            if (!IsAvailable(petId, pointId)) return false;
            Release(petId);
            owners[pointId] = petId;
            return true;
        }

        public void Release(string petId)
        {
            string previous = null;
            foreach (var pair in owners)
                if (pair.Value == petId) { previous = pair.Key; break; }
            if (previous != null) owners.Remove(previous);
        }

        public bool TryReserveReachable(string petId, string kind, Vector2 from, Predicate<Vector2Int> canFace,
            Predicate<Vector2> hasRoom, out HabitatPoint point, out Queue<Vector2> path)
        {
            point = null; path = null;
            var start = Grid.Safe(from);
            foreach (var candidate in Points)
            {
                if (candidate.kind != kind || !IsAvailable(petId, candidate.id) ||
                    (hasRoom != null && !hasRoom(candidate.Position))) continue;
                var route = Grid.Path(from, candidate.Position, canFace, hasRoom);
                if (route.Count == 0 && (start - candidate.Position).sqrMagnitude > .0001f) continue;
                if (path != null && route.Count >= path.Count) continue;
                point = candidate; path = route;
            }
            return point != null && TryReserve(petId, point.id);
        }

        Sprite ReadArt(MapDefinition def, string name, Vector2 pivot)
        {
            var texture = Resources.Load<Texture2D>("Worlds/" + def.artDirectory + "/" + name);
            if (!texture) throw new ArgumentException("Missing room artwork: " + name);
            var sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                pivot, def.pixelsPerUnit, 0, SpriteMeshType.FullRect);
            owned.Add(sprite);
            return sprite;
        }

        Sprite OwnGenerated(Sprite sprite)
        {
            generatedTextures.Add(sprite.texture); owned.Add(sprite); return sprite;
        }
        void Update()
        {
            if (!nightLayer || Time.unscaledTime < nextLightingUpdate) return;
            nextLightingUpdate = Time.unscaledTime + 2;
            ApplyLocalLighting(HabitatLocalClock.LocalNow.TimeOfDay);
        }

        public void ApplyLocalLighting(TimeSpan timeOfDay)
        {
            if (!nightLayer) return;
            float hour = (float)timeOfDay.TotalHours;
            float night = hour < 12 ? 1 - Mathf.InverseLerp(5.5f, 8, hour) :
                Mathf.InverseLerp(17.5f, 20.5f, hour);
            nightLayer.color = new Color(1, 1, 1, Mathf.SmoothStep(0, 1, night));
            nightLayer.enabled = night > 0;
        }

        SpriteRenderer Place(string label, Vector2 p, int order, Sprite sprite)
        {
            var obj = new GameObject(label); obj.transform.SetParent(transform); obj.transform.position = p;
            var r = obj.AddComponent<SpriteRenderer>(); r.sprite = sprite; r.sortingOrder = order;
            return r;
        }
        public static int Order(float y) => -Mathf.RoundToInt(y * 100);
        static void DisposeObject(UnityEngine.Object obj)
        {
            if (Application.isPlaying) Destroy(obj); else DestroyImmediate(obj);
        }
        void DisposeArt()
        {
            foreach (var s in owned) DisposeObject(s);
            foreach (var t in generatedTextures) DisposeObject(t);
            owned.Clear(); generatedTextures.Clear();
        }
        void OnDestroy() => DisposeArt();
    }
}
