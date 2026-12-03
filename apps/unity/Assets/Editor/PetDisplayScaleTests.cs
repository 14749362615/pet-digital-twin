using System;
using System.Collections.Generic;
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
                CheckLiveResize(texture, clip);
            }
            finally { UnityEngine.Object.DestroyImmediate(texture); }
        }

        static void CheckLiveResize(Texture2D texture, ClipDefinition clip)
        {
            const long utc = 1800000000;
            const float dogScale = 1.68f;
            var obj = new GameObject("比格犬体型验证");
            var frame = AtlasStore.CreateFrame(texture, clip, 0, dogScale);
            try
            {
                obj.transform.position = new Vector3(2, -.75f, 0);
                var player = obj.AddComponent<PetPlayer>();
                player.Initialize(null, new List<ClipDefinition>(), "dog");
                var map = obj.AddComponent<Habitat>();
                var actor = obj.AddComponent<PetBehaviour>();
                actor.UtcNowOverride = () => utc;
                var state = RoutineEngine.Create("dog", "dog", utc, 480);
                var mask = RoutineEngine.Mask("sleep");
                RoutineEngine.Choose(state, utc, mask);
                Check(RoutineEngine.Enter(state, "sleep", utc, mask), "未能准备睡眠测试。");
                var peers = new Dictionary<string, PetBehaviour> { { "dog", actor } };
                actor.Bind(new Placement { pet_id = "dog", direction = "right", routine = state }, "dog", player,
                    map, () => peers.Values);
                var body = actor.VisibleSprite;
                body.sprite = frame;
                string before = JsonUtility.ToJson(actor.Routine);
                Vector2 feet = actor.ObservationPosition;
                Check(PetPlayer.MaxDisplayScale == 10f, "应允许把单只宠物的显示倍率设为十倍。");
                foreach (float absolute in new[] { .5f, 2.25f, 3f, 7.35f, 10f, dogScale })
                {
                    actor.SetDisplayScale(absolute);
                    Check(body.sprite == frame && Mathf.Approximately(body.bounds.size.x, absolute) &&
                        Mathf.Approximately(body.bounds.size.y, absolute) && actor.ObservationPosition == feet &&
                        JsonUtility.ToJson(actor.Routine) == before, "即时调整须保持同一帧、落脚点和原睡眠进度。");
                }
                actor.SetDisplayScale(PetPlayer.MaxDisplayScale + 1);
                actor.SetDisplayScale(float.NaN); actor.SetDisplayScale(float.NegativeInfinity);
                Check(actor.ObservationScale == PetPlayer.MaxDisplayScale, "非有限数值不能改变已设置的体型。");
                actor.SetDisplayScale(-1);
                Check(actor.ObservationScale == PetPlayer.MinDisplayScale, "最小体型应被限制到有效范围。");

                state.current = "return_home"; state.startedUtc = utc;
                obj.SendMessage("StartPresentation", "return_home");
                var crossing = actor.VisibleSprite;
                var person = obj.transform.Find("玄关/模拟家庭成员").GetComponent<SpriteRenderer>();
                var humanBounds = person.bounds;
                var crossingFeet = actor.ObservationPosition;
                Check(crossing != body && crossing.sprite == frame && person.enabled, "归家途中应显示宠物替身与家人。");
                var rootPosition = actor.transform.position;
                string crossingState = JsonUtility.ToJson(actor.Routine);
                actor.SetDisplayScale(10);
                Check(Mathf.Approximately(crossing.bounds.size.x, 10) && crossing.sprite == frame &&
                    Vector2.Distance(actor.ObservationPosition, crossingFeet) < .0001f &&
                    actor.transform.position == rootPosition && JsonUtility.ToJson(actor.Routine) == crossingState &&
                    Vector3.Distance(person.bounds.center, humanBounds.center) < .0001f &&
                    Vector3.Distance(person.bounds.size, humanBounds.size) < .0001f,
                    "调整途中犬的体型不能移动玄关通行路径或缩放家人。");
                obj.SendMessage("ResetPresentation");
                Check(actor.VisibleSprite == body && Mathf.Approximately(body.bounds.size.x, 10) &&
                    clip.distancePerCycle == .75f && clip.durationsMs[0] == 110,
                    "结束出入门表现时，宠物应保持选定的体型。");
            }
            finally { UnityEngine.Object.DestroyImmediate(obj); UnityEngine.Object.DestroyImmediate(frame); }
        }
    }
}
