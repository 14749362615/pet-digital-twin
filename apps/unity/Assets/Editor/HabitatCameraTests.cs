using System;
using UnityEngine;

namespace AnimalTwin.Editor
{
    public static class HabitatCameraTests
    {
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }
        public static void Run()
        {
            var framing = new HabitatCameraFraming();
            var map = new Vector2(24, 14);
            var viewport = new Vector2(1366, 680);
            var pets = new[] { new PetCameraTarget("cat", Vector2.zero),
                new PetCameraTarget("dog", new Vector2(2, 0)), new PetCameraTarget("third", new Vector2(-10, 0)) };
            HabitatShot Shot(string id = "cat", bool focus = false) => framing.Frame(pets, id, focus, viewport, map);
            var shot = Shot();
            Check(shot.Count == 2 && shot.Anchor == "cat" && shot.Center.x == 1 &&
                .73f * viewport.y / (2 * shot.HalfHeight) > 82, "近景须让猫狗同框，第三只远处宠物不应把镜头拉远。");
            pets[1] = new PetCameraTarget("dog", new Vector2(10.3f, 0));
            Check(Shot().Count == 2, "稍离开加入阈值不应立即拆组。");
            pets[1] = new PetCameraTarget("dog", new Vector2(15, 0));
            Check(Shot().Count == 1 && Shot("dog").Anchor == "dog", "两宠分开时应以选中对象为近景主体。");
            pets[1] = new PetCameraTarget("dog", new Vector2(10.3f, 0));
            Check(Shot().Count == 1, "拆组后须真正靠近才能重新同框。");
            pets[1] = new PetCameraTarget("dog", new Vector2(2, 0));
            Check(Shot("dog", true).Count == 1 && Shot("dog").Count == 2, "临时定位结束应恢复同框。");
            pets[1] = new PetCameraTarget("dog", new Vector2(-8.75f, -.75f), true);
            Check(Shot("dog").Anchor == "cat" && Shot("dog", true).Anchor == "dog" && Shot("dog", true).Count == 0,
                "默认应观察在场的猫，明确定位外出犬时应取景玄关。");
            foreach (var screen in new[] { new Vector2(1080, 632), viewport, new Vector2(900, 900) })
            {
                var empty = framing.Frame(Array.Empty<PetCameraTarget>(), null, false, screen, map);
                Check(empty.Count == 0 && empty.HalfHeight >= map.y / 2 && empty.HalfHeight * screen.x / screen.y >= map.x / 2 - .001f,
                    "没有在场宠物时，各种窗口比例均应容纳完整场景。");
            }
            foreach (var screen in new[] { new Vector2(1080, 632), viewport })
            {
                framing.Reset();
                var windowAndBowl = new[] { new PetCameraTarget("cat", new Vector2(-4.25f, -.75f)),
                    new PetCameraTarget("dog", new Vector2(2.25f, -.75f)) };
                var together = framing.Frame(windowAndBowl, "cat", false, screen, map);
                Check(together.Count == 2 && .73f * screen.y / (2 * together.HalfHeight) > 80,
                    "窗边的猫和蓝碗旁的犬初次进入时应清晰同框。");
                windowAndBowl[0] = new PetCameraTarget("cat", new Vector2(6.75f, -.75f));
                windowAndBowl[1] = new PetCameraTarget("dog", new Vector2(-8.75f, -.75f));
                Check(framing.Frame(windowAndBowl, "cat", false, screen, map).Count == 1,
                    "位于猫砂盆和玄关、相距十五个单位的宠物应自动切为近景。");
            }
        }
    }
}
