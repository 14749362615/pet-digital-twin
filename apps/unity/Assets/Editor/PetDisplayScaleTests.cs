using System;
using UnityEngine;

namespace AnimalTwin.Editor
{
    public static class PetDisplayScaleTests
    {
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

        public static void Run()
        {
            var texture = new Texture2D(256, 128, TextureFormat.RGBA32, false);
            var clip = new ClipDefinition { frameWidth = 128, frameHeight = 128, frameCount = 2,
                rows = 1, columns = 2, pivotX = .5f, pivotY = .125f, pixelsPerUnit = 128,
                distancePerCycle = .75f, durationsMs = new[] { 110, 110 } };
            try
            {
                foreach (var species in new[] { "cat", "dog", "other" })
                {
                    float factor = PetPlayer.ScaleForSpecies(species);
                    float expected = species == "cat" ? 1.17f : species == "dog" ? 1.68f : 1f;
                    for (int frame = 0; frame < clip.frameCount; frame++)
                    {
                        var sprite = AtlasStore.CreateFrame(texture, clip, frame, factor);
                        try
                        {
                            Check(sprite.rect == clip.FrameRect(frame) && sprite.pivot == new Vector2(64, 16),
                                "每帧必须保留发布素材的裁剪与落脚点。");
                            Check(Mathf.Approximately(sprite.bounds.size.x, expected) &&
                                Mathf.Approximately(sprite.bounds.size.y, expected) &&
                                Mathf.Abs(sprite.bounds.min.y + 16 / sprite.pixelsPerUnit) < .00001f,
                                "体型应围绕脚底等比缩放。");
                        }
                        finally { UnityEngine.Object.DestroyImmediate(sprite); }
                    }
                }
                Check(clip.pixelsPerUnit == 128 && clip.distancePerCycle == .75f && clip.durationsMs[0] == 110,
                    "显示比例不得改写素材的像素密度、步幅或帧时长。");
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }
    }
}
