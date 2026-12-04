using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using UnityEngine;

namespace AnimalTwin
{
    // Portraits are private to this login and live only in memory. The fallback
    // copies a single frame once, so atlas eviction and later poses cannot alter it.
    public sealed class HabitatPortraits : MonoBehaviour
    {
        sealed class Entry
        {
            public Texture2D Photo;
            public RenderTexture Frame;
            public bool Requested, Loading;
            public int LastUsed;
            public string Error;
        }

        const int Capacity = 48;
        readonly Dictionary<string, Entry> entries = new Dictionary<string, Entry>();
        WorldApi owner;
        int generation, requests;

        public void Bind(WorldApi account, int revision)
        {
            if (ReferenceEquals(owner, account) && generation == revision) return;
            Clear();
            owner = account;
            generation = revision;
        }

        public Texture Get(string id, PetBehaviour actor)
        {
            if (owner == null || string.IsNullOrEmpty(id)) return null;
            if (!entries.TryGetValue(id, out var entry))
            {
                if (entries.Count >= Capacity) EvictOne();
                entry = new Entry();
                entries.Add(id, entry);
            }
            entry.LastUsed = Time.frameCount;
            if (Event.current.type == EventType.Repaint)
            {
                if (!entry.Requested && requests < 2)
                {
                    entry.Requested = entry.Loading = true;
                    _ = Fetch(owner, generation, id, entry);
                }
                if (!entry.Photo && !entry.Frame && actor)
                {
                    var source = actor.GetComponent<SpriteRenderer>()?.sprite;
                    if (source) entry.Frame = CopyFrame(source);
                }
            }
            return entry.Photo ? (Texture)entry.Photo : entry.Frame;
        }

        public string Error(string id) =>
            id != null && entries.TryGetValue(id, out var entry) && !entry.Photo && !entry.Frame ? entry.Error : null;

        public bool Loading(string id) => entries.TryGetValue(id, out var entry) && (!entry.Requested || entry.Loading);

        // The endpoint returns a bounded JPEG. Check its dimensions before the
        // native decoder allocates a texture, including for a misconfigured server.
        static bool IsSmallJpeg(byte[] bytes)
        {
            if (bytes.Length < 4 || bytes[0] != 0xff || bytes[1] != 0xd8) return false;
            int at = 2;
            while (at + 3 < bytes.Length && bytes[at] == 0xff)
            {
                while (at < bytes.Length && bytes[at] == 0xff) at++;
                if (at + 2 >= bytes.Length) return false;
                int marker = bytes[at++];
                if (marker == 0xda || marker == 0xd9) return false;
                int length = bytes[at] * 256 + bytes[at + 1];
                if (length < 2 || at + length > bytes.Length) return false;
                if (marker >= 0xc0 && marker <= 0xc2)
                {
                    if (length < 8) return false;
                    int h = bytes[at + 3] * 256 + bytes[at + 4], w = bytes[at + 5] * 256 + bytes[at + 6];
                    return w > 0 && h > 0 && w <= 192 && h <= 192;
                }
                at += length;
            }
            return false;
        }

        async Task Fetch(WorldApi account, int revision, string id, Entry entry)
        {
            requests++;
            Texture2D photo = null;
            try
            {
                var path = "/api/pets/" + Uri.EscapeDataString(id) + "/portrait";
                var bytes = await account.Bytes("GET", path, null, 192 * 1024);
                if (!this || !ReferenceEquals(owner, account) || generation != revision ||
                    !entries.TryGetValue(id, out var active) || !ReferenceEquals(active, entry)) return;
                if (!IsSmallJpeg(bytes)) throw new FormatException("Invalid portrait dimensions");
                photo = new Texture2D(2, 2, TextureFormat.RGB24, false);
                if (!ImageConversion.LoadImage(photo, bytes, true) || photo.width > 192 || photo.height > 192)
                    throw new FormatException("Invalid portrait thumbnail");
                photo.filterMode = FilterMode.Bilinear;
                photo.wrapMode = TextureWrapMode.Clamp;
                entry.Photo = photo;
                photo = null;
                if (entry.Frame) { entry.Frame.Release(); Destroy(entry.Frame); entry.Frame = null; }
            }
            catch (Exception error)
            {
                if (this && ReferenceEquals(owner, account) && generation == revision)
                    entry.Error = ClientErrors.ForDisplay(error, "无法读取宠物头像，请刷新后重试。");
            }
            finally
            {
                if (photo) Destroy(photo);
                entry.Loading = false;
                requests--;
            }
        }

        static RenderTexture CopyFrame(Sprite sprite)
        {
            Texture texture = sprite.texture;
            Rect rect = sprite.textureRect;
            var size = new Vector2(rect.width / texture.width, rect.height / texture.height);
            var offset = new Vector2(rect.x / texture.width, rect.y / texture.height);
            var copy = new RenderTexture(96, 96, 0, RenderTextureFormat.ARGB32) {
                filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            RenderTexture previous = RenderTexture.active;
            try { Graphics.Blit(texture, copy, size, offset); }
            finally { RenderTexture.active = previous; }
            return copy;
        }

        void EvictOne()
        {
            string oldest = null;
            foreach (var item in entries)
                if (!item.Value.Loading && (oldest == null || item.Value.LastUsed < entries[oldest].LastUsed))
                    oldest = item.Key;
            if (oldest == null) return;
            Release(entries[oldest]); entries.Remove(oldest);
        }

        public void Invalidate(string id)
        {
            if (!entries.TryGetValue(id, out var previous)) return;
            Release(previous); entries.Remove(id);
        }

        static void Release(Entry entry)
        {
            if (entry.Photo) Destroy(entry.Photo);
            if (entry.Frame) { entry.Frame.Release(); Destroy(entry.Frame); }
        }

        void Clear()
        {
            foreach (var item in entries.Values) Release(item);
            entries.Clear();
            owner = null;
        }

        void OnDestroy() => Clear();
    }
}
