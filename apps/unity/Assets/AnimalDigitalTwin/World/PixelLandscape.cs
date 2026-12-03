using System;
using UnityEngine;

namespace AnimalTwin
{
    // All coordinates are authored at a common pixel density with north-west lighting.
    public static class PixelLandscape
    {
        const int Ppu = 20;
        sealed class Canvas
        {
            public readonly int W, H;
            readonly Color32[] data;
            public Canvas(int w, int h) { W = w; H = h; data = new Color32[w * h]; }
            public void Dot(int x, int y, Color color)
            { if (x >= 0 && x < W && y >= 0 && y < H) data[y * W + x] = color; }
            public void Box(int x, int y, int w, int h, Color color)
            { for (int i = x; i < x + w; i++) for (int j = y; j < y + h; j++) Dot(i, j, color); }
            public void Oval(int x, int y, int rx, int ry, Color color)
            {
                for (int i = -rx; i <= rx; i++) for (int j = -ry; j <= ry; j++)
                    if (i * i * ry * ry + j * j * rx * rx <= rx * rx * ry * ry) Dot(x + i, y + j, color);
            }
            public Sprite Sprite(Vector2 pivot)
            {
                var tex = new Texture2D(W, H, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
                tex.SetPixels32(data); tex.Apply(false, true);
                return UnityEngine.Sprite.Create(tex, new Rect(0, 0, W, H), pivot, Ppu, 0, SpriteMeshType.FullRect);
            }
        }
        static Color32 C(int hex) => new Color32((byte)(hex >> 16), (byte)(hex >> 8), (byte)hex, 255);
        public static Sprite Ground(int width, int height, int seed)
        {
            var canvas = new Canvas(width * Ppu, height * Ppu);
            var random = new System.Random(seed);
            var palette = new[] { C(0x99b965), C(0xa7c46b), C(0xb4c979), C(0x9bbf6c) };
            for (int x = 0; x < canvas.W; x++)
            for (int y = 0; y < canvas.H; y++)
            {
                double curve = canvas.H * 0.45 + 25 * Math.Sin(x / 75.0 + seed);
                double field = Math.Sin(x / 39.0 + y / 53.0) + Math.Cos(y / 22.0 - x / 86.0);
                bool road = Math.Abs(y - curve) < 11 + Math.Sin(x / 24.0) * 3 + random.NextDouble() * 1.4;
                canvas.Dot(x, y, road ? (random.Next(21) == 0 ? C(0xc4aa78) : C(0xd8bf8a)) :
                    palette[Mathf.Clamp((int)(field + 2), 0, 3)]);
            }
            for (int i = 0; i < canvas.W * canvas.H / 52; i++)
            {
                int x = random.Next(canvas.W), y = random.Next(canvas.H);
                if (Math.Abs(y - (canvas.H * .45 + 25 * Math.Sin(x / 75.0 + seed))) < 15) continue;
                canvas.Box(x, y, 3, 1, C(0x89ab62)); canvas.Dot(x, y + 1, C(0xc4d28a));
                if (i % 9 == 0)
                {
                    canvas.Dot(x + 2, y + 1, C(0x779b53)); canvas.Box(x + 1, y + 2, 2, 1, i % 2 == 0 ? C(0xffe8af) : C(0xf7c3a4));
                }
            }
            return canvas.Sprite(Vector2.one * .5f);
        }
        public static Sprite Prop(string kind)
        {
            var c = new Canvas(64, 68);
            if (kind == "pond")
            {
                c.Oval(32, 15, 30, 13, C(0x81965b)); c.Oval(31, 16, 29, 11, C(0x9ebab0));
                c.Oval(31, 16, 26, 9, C(0x76a6ab)); c.Oval(28, 17, 21, 7, C(0x719ca6));
                c.Box(13, 18, 9, 1, C(0xc0d6bb)); c.Box(33, 14, 11, 1, C(0xaacbc0));
                c.Oval(18, 21, 3, 1, C(0x73966e)); c.Oval(24, 22, 3, 1, C(0xb1c584));
            }
            else if (kind == "stone")
            {
                c.Oval(34, 9, 12, 4, C(0x87935f)); c.Oval(31, 12, 10, 6, C(0x747b6a));
                c.Oval(29, 14, 8, 5, C(0x9eaa91)); c.Box(23, 16, 7, 2, C(0xc2c4a1));
            }
            else
            {
                c.Oval(38, 9, 20, 5, C(0x859b61)); c.Box(27, 8, 8, 25, C(0x735a45));
                c.Box(27, 9, 3, 21, C(0xaa8257)); c.Box(21, 22, 10, 4, C(0x876947));
                c.Oval(32, 36, 22, 16, C(0x4d704c)); c.Oval(20, 39, 14, 13, C(0x608452));
                c.Oval(40, 39, 17, 14, C(0x668953)); c.Oval(30, 49, 16, 14, C(0x789951));
                c.Oval(20, 45, 12, 9, C(0x8fa854)); c.Oval(26, 52, 11, 8, C(0xa5b85d));
                c.Oval(44, 43, 8, 6, C(0x82a452)); c.Box(16, 48, 5, 1, C(0xb6c66e));
                var rand = new System.Random(41);
                for (int i = 0; i < 26; i++)
                {
                    int x = rand.Next(14, 47), y = rand.Next(33, 52);
                    c.Box(x, y, 3, 1, i % 2 == 0 ? C(0x72974e) : C(0x9bb05f));
                    if (kind == "apple" && i % 3 == 0)
                    {
                        c.Box(x, y, 3, 3, C(0xb86b50)); c.Dot(x, y + 2, C(0xe99865));
                    }
                }
            }
            return c.Sprite(new Vector2(.5f, 8 / 68f));
        }
    }
}
