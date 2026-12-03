using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace AnimalTwin
{
    public sealed class AtlasStore : IDisposable
    {
        sealed class Atlas
        {
            public Texture2D Texture;
            public Sprite[] Sprites;
            public int LastUse;
            public long Size;
            public void Release()
            {
                foreach (var sprite in Sprites) if (sprite) UnityEngine.Object.Destroy(sprite);
                if (Texture) UnityEngine.Object.Destroy(Texture);
            }
        }
        readonly Dictionary<string, Atlas> entries = new Dictionary<string, Atlas>();
        readonly Dictionary<string, Task<Sprite[]>> downloads = new Dictionary<string, Task<Sprite[]>>();
        readonly WorldApi api;
        readonly float displayScale;
        readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        int counter;
        long totalBytes;
        public AtlasStore(WorldApi api, float displayScale = 1f) { this.api = api; this.displayScale = displayScale; }

        public static Sprite CreateFrame(Texture2D texture, ClipDefinition clip, int index, float displayScale)
        {
            // A per-pet display density keeps the authored ground pivot and both axes in proportion.
            return Sprite.Create(texture, clip.FrameRect(index), new Vector2(clip.pivotX, clip.pivotY),
                clip.pixelsPerUnit / displayScale, 0, SpriteMeshType.FullRect);
        }

        public async Task<Sprite[]> Get(ClipDefinition clip)
        {
            if (entries.TryGetValue(clip.Key, out var cached))
            {
                cached.LastUse = ++counter;
                return cached.Sprites;
            }
            if (downloads.TryGetValue(clip.Key, out var pending)) return await pending;
            var transfer = Load(clip);
            downloads.Add(clip.Key, transfer);
            try { return await transfer; }
            finally { downloads.Remove(clip.Key); }
        }

        async Task<Sprite[]> Load(ClipDefinition clip)
        {
            var cancel = lifetime.Token;
            byte[] data = await api.Bytes("GET", clip.Link.sheet_url, null, 24 * 1024 * 1024);
            cancel.ThrowIfCancellationRequested();
            int width = clip.columns * clip.frameWidth, height = clip.rows * clip.frameHeight;
            await Task.Run(() => CheckPng(data, clip.atlasSha256, width, height), cancel);
            // A file URI allows Unity's native DownloadHandlerTexture worker to decode the verified PNG.
            string file = Path.Combine(Application.temporaryCachePath, "field-atlas-" + Guid.NewGuid().ToString("N") + ".png");
            Texture2D texture = null;
            try
            {
                await Task.Run(() => File.WriteAllBytes(file, data), cancel);
                cancel.ThrowIfCancellationRequested();
                using (var request = UnityWebRequestTexture.GetTexture(new Uri(file).AbsoluteUri, true))
                {
                    await WorldApi.Send(request, cancel);
                    if (request.result != UnityWebRequest.Result.Success)
                        throw ClientErrors.ForUser(new IOException("无法读取动作图集，请在工作室检查并重新导出图集。"));
                    texture = DownloadHandlerTexture.GetContent(request);
                }
                texture.filterMode = FilterMode.Point;
                texture.wrapMode = TextureWrapMode.Clamp;
                var atlas = new Atlas { Texture = texture, Sprites = new Sprite[clip.frameCount],
                    LastUse = ++counter, Size = (long)width * height * 4 };
                for (int i = 0; i < atlas.Sprites.Length; i++)
                    atlas.Sprites[i] = CreateFrame(texture, clip, i, displayScale);
                entries.Add(clip.Key, atlas);
                totalBytes += atlas.Size;
                texture = null;
                return atlas.Sprites;
            }
            finally
            {
                if (texture) UnityEngine.Object.Destroy(texture);
                if (File.Exists(file)) File.Delete(file);
            }
        }

        public void Trim(ClipDefinition current)
        {
            while ((entries.Count > 4 || totalBytes > 24L * 1024 * 1024) && entries.Count > 1)
            {
                string oldest = null;
                foreach (var entry in entries)
                    if (entry.Key != current.Key && (oldest == null || entry.Value.LastUse < entries[oldest].LastUse))
                        oldest = entry.Key;
                if (oldest == null) break;
                totalBytes -= entries[oldest].Size;
                entries[oldest].Release();
                entries.Remove(oldest);
            }
        }
        public void Dispose()
        {
            lifetime.Cancel();
            lifetime.Dispose();
            foreach (var item in entries.Values) item.Release();
            entries.Clear();
        }
        static int Int32BE(byte[] bytes, int p) =>
            (bytes[p] << 24) | (bytes[p + 1] << 16) | (bytes[p + 2] << 8) | bytes[p + 3];
        public static void CheckPng(byte[] bytes, string hash, int width, int height)
        {
            if (bytes == null || bytes.Length < 33 || Int32BE(bytes, 0) != unchecked((int)0x89504e47) ||
                Int32BE(bytes, 4) != 0x0d0a1a0a || Int32BE(bytes, 12) != 0x49484452 ||
                Int32BE(bytes, 16) != width || Int32BE(bytes, 20) != height)
                throw ClientErrors.ForUser(new InvalidDataException("图集格式或尺寸与动画配置不符，请在工作室检查这个动作版本。"));
            using (var sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", ""), hash,
                    StringComparison.OrdinalIgnoreCase))
                    throw ClientErrors.ForUser(new InvalidDataException("动作图集未通过完整性校验，请重新加载。如果仍然失败，请检查已发布的版本。"));
        }
    }
}
