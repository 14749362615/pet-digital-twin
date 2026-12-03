using System;
using UnityEngine;

namespace AnimalTwin.Editor
{
    public static class HabitatCameraTests
    {
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        static ClipDefinition NeutralSample(int x, int y, int width, int height)
        {
            // Bounds from the first approved 128px standing frames, relative to the same foot pivot.
            var m = new FrameSilhouette { x = x, y = y, width = width, height = height };
            return new ClipDefinition { actionId = "idle", frameCount = 4, frameWidth = 128, frameHeight = 128, pixelsPerUnit = 128,
                pivotX = .5f, pivotY = .125f, frames = new[] { m, m, m, m } };
        }

        static void CheckRoom(HabitatShot shot, Vector2 viewport, PetCameraTarget pet)
        {
            float halfWidth = shot.HalfHeight * viewport.x / viewport.y;
            Check(pet.Body.xMin > shot.Center.x - halfWidth + .49f && pet.Body.xMax < shot.Center.x + halfWidth - .49f &&
                  pet.Body.yMin > shot.Center.y - shot.HalfHeight + .52f && pet.Body.yMax < shot.Center.y + shot.HalfHeight - .72f,
                "应按可见身形给宠物的脚底、头顶与两侧留白。");
        }

        public static void Run()
        {
            var framing = new HabitatCameraFraming();
            var map = new Vector2(24, 14);
            var viewport = new Vector2(1366, 680);
            var catClip = NeutralSample(16, 16, 96, 96);
            var dogClip = NeutralSample(12, 19, 104, 93);
            const float catScale = 1.17f, dogScale = 1.68f;
            Rect catBody = HabitatCameraFraming.StableFootprint(new[] { catClip }, catScale);
            Rect dogBody = HabitatCameraFraming.StableFootprint(new[] { dogClip }, dogScale);
            var jump = NeutralSample(0, 0, 128, 128); jump.actionId = "jump";
            catClip.frames[3] = jump.frames[0]; // One atypically broad frame within a normal loop.
            Check(catBody == HabitatCameraFraming.StableFootprint(new[] { catClip, jump }, catScale),
                "单帧外扩或一次跳跃不应使镜头长期缩小。");
            Check(HabitatCameraFraming.StableFootprint(null, dogScale).height > catBody.height,
                "缺少旧版轮廓元数据时也应按宠物体型保留范围。");
            PetCameraTarget Cat(float x, float y = 0) => new PetCameraTarget("cat", new Vector2(x, y), catBody);
            PetCameraTarget Dog(float x, float y = 0, bool away = false) => new PetCameraTarget("dog", new Vector2(x, y), dogBody, away);

            var pets = new[] { Cat(0), Dog(2), new PetCameraTarget("third", new Vector2(-11.7f, 0), catBody) };
            HabitatShot Shot(string id = "cat", bool focus = false) => framing.Frame(pets, id, focus, viewport, map);
            var shot = Shot();
            Check(shot.Count == 2 && shot.Anchor == "cat" && shot.Center.x > 1 && shot.Center.x < 1.25f,
                "近邻应按各自的可见身形同框，远处第三只宠物应留在画外。");
            CheckRoom(shot, viewport, pets[0]); CheckRoom(shot, viewport, pets[1]);
            pets[1] = Dog(10.3f);
            Check(Shot().Count == 2, "组内轻微移动不应立即拆组。");
            pets[1] = Dog(15);
            Check(Shot().Count == 1 && Shot("dog").Anchor == "dog", "相距较远时应以选中宠物为主体。");
            pets[1] = Dog(10.3f);
            Check(Shot().Count == 1, "拆组后须真正靠近才能重新同框。");
            pets[1] = Dog(2);
            Check(Shot("dog", true).Count == 1 && Shot("dog").Count == 2, "临时定位结束应恢复近邻同框。");
            pets[1] = Dog(-8.75f, -.75f, true);
            Check(Shot("dog").Anchor == "cat" && Shot("dog", true).Anchor == "dog" && Shot("dog", true).Count == 0,
                "默认观察在场宠物，明确选择外出犬时可短暂定位玄关。");

            foreach (var screen in new[] { new Vector2(1080, 632), viewport, new Vector2(900, 900) })
            {
                var empty = framing.Frame(Array.Empty<PetCameraTarget>(), null, false, screen, map);
                Check(empty.Count == 0 && empty.HalfHeight >= map.y / 2 && empty.HalfHeight * screen.x / screen.y >= map.x / 2 - .001f,
                    "没有在场宠物时，各种窗口均应容纳全屋。");
                float aspect = screen.x / screen.y;
                var edge = HabitatCameraFraming.ClampCenter(new Vector2(25, -20), map, 2, aspect);
                Check(Mathf.Approximately(edge.x + 2 * aspect, map.x / 2) &&
                      Mathf.Approximately(edge.y - 2, -map.y / 2),
                    "手动平移与缩放不能穿过房间边界。");
            }
            foreach (var screen in new[] { new Vector2(1080, 632), viewport })
            {
                framing.Reset();
                var atHome = new[] { Cat(-4.25f, -.75f), Dog(2.25f, -.75f) };
                var near = framing.Frame(atHome, "cat", false, screen, map);
                float pixels = screen.y / (2 * near.HalfHeight);
                float catPx = 96 / 128f * catScale * pixels, dogPx = 93 / 128f * dogScale * pixels;
                Check(near.Count == 2 && catPx > 100 && catPx < 120 && dogPx > 138 && dogPx < 162 &&
                      dogPx > catPx * 1.3f && near.HalfHeight * 2 > 4.7f,
                    "保留家居环境时，样例猫的真实站姿应略大于原画面，犬的轮廓应明显更高。");
                CheckRoom(near, screen, atHome[0]); CheckRoom(near, screen, atHome[1]);
                var again = framing.Frame(atHome, "dog", false, screen, map);
                Check(again.Center == near.Center && again.HalfHeight == near.HalfHeight,
                    "同框时切换名单顺序或选择另一只宠物，不应改变画面构图。");
                atHome[0] = Cat(6.75f, -.75f); atHome[1] = Dog(-8.75f, -.75f);
                Check(framing.Frame(atHome, "cat", false, screen, map).Count == 1,
                    "猫砂盆与玄关相距较远，应自动切为单只近景。");
            }
            var giantDog = HabitatCameraFraming.StableFootprint(new[] { dogClip }, 10);
            foreach (var screen in new[] { new Vector2(1080, 632), viewport, new Vector2(640, 800) })
            foreach (var feet in new[] { new Vector2(-8.75f, -.75f), new Vector2(11.25f, 5.75f), new Vector2(-11.25f, -5.75f) })
            {
                framing.Reset();
                var edgePet = new PetCameraTarget("dog", feet, giantDog);
                var close = framing.Frame(new[] { edgePet }, "dog", false, screen, map);
                Check(close.Count == 1 && close.Anchor == "dog", "边缘的十倍犬应保持为观察主体。");
                CheckRoom(close, screen, edgePet);
            }
        }
    }
}
