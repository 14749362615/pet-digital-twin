using System;
using System.Collections.Generic;
using UnityEngine;

namespace AnimalTwin.Editor
{
    public static class HomeSceneTests
    {
        static void Check(bool passed, string message)
        {
            if (!passed) throw new InvalidOperationException(message);
        }

        static void CheckReservedDetour(Habitat habitat)
        {
            var water = habitat.FindPoint("home.water.blue");
            var cat = habitat.FindPoint("home.window.sill").Position;
            var from = new Vector2(-5.25f, -.75f);
            const long utc = 1800000000;
            var state = RoutineEngine.Create("dog", "dog", utc, 480);
            Check(RoutineEngine.Choose(state, utc, RoutineEngine.Mask("drink")) == "drink", "未能准备饮水意图。");
            Check(habitat.TryReserve("dog", water.id), "未能预约水碗。");
            state.targetId = water.id;
            var rng = state.rng;
            var wait = new ReservedDetour();
            int searches = 0;
            bool sealedPath = false;
            Queue<Vector2> Plan(Vector2 point)
            {
                searches++;
                Check(point == water.Position, "绕行必须保留原目的地。");
                return habitat.Grid.Path(from, point, null,
                    at => !sealedPath && (at - cat).sqrMagnitude >= PetBehaviour.Clearance * PetBehaviour.Clearance);
            }
            for (int frame = 0; frame < 12; frame++)
                Check(wait.Blocked(frame / 30f, "dog", state, habitat, Plan, out _) == DetourResult.Wait,
                    "迎面相遇时应先短暂停步。");
            Check(searches == 0, "短等期间不应逐帧重算路径。");
            Check(wait.Blocked(.45f, "dog", state, habitat, Plan, out var route) == DetourResult.Replanned &&
                searches == 1 && route.Count > 0, "未能绕开窗边宠物到达水碗。");
            Vector2 end = from; bool turned = false;
            foreach (var point in route)
            {
                Check((point - cat).sqrMagnitude >= PetBehaviour.Clearance * PetBehaviour.Clearance, "绕行路径穿过另一只宠物。");
                end = point; turned |= point.y != from.y;
            }
            Check(turned && end == water.Position && state.pending == "drink" && state.rng == rng &&
                string.IsNullOrEmpty(state.current) && state.targetId == water.id && habitat.HasReservation("dog", water.id),
                "绕行应保留预约、意图及随机序列，在到达前不进入饮水。");

            wait.NewJourney(); sealedPath = true; searches = 0;
            var result = DetourResult.Wait;
            for (int frame = 0; frame <= 240 && result == DetourResult.Wait; frame++)
                result = wait.Blocked(10 + frame / 60f, "dog", state, habitat, Plan, out _);
            Check(result == DetourResult.Abandon && searches == 3 && state.rng == rng,
                "持续封路必须在四秒内终止，且重试次数有界。");
            habitat.Release("dog");
            wait.NewJourney();
            Check(wait.Blocked(20, "dog", state, habitat, Plan, out _) == DetourResult.Abandon && searches == 3,
                "预约已释放时不应继续绕行。");
        }

        public static void Run()
        {
            var root = new GameObject("住宅场景验证");
            try
            {
                var habitat = root.AddComponent<Habitat>();
                habitat.Load("home");
                var scene = JsonUtility.FromJson<MapDefinition>(Resources.Load<TextAsset>("Worlds/home").text);
                var ground = root.transform.Find("Ground").GetComponent<SpriteRenderer>();
                Check(ground.sprite.texture.width == scene.width * scene.pixelsPerUnit &&
                    ground.sprite.texture.height == scene.height * scene.pixelsPerUnit, "住宅画幅与导航世界尺寸不一致。");
                var lamps = root.transform.Find("Evening light").GetComponent<SpriteRenderer>();
                habitat.ApplyLocalLighting(TimeSpan.FromHours(12));
                Check(!lamps.enabled && lamps.sprite.texture != ground.sprite.texture, "白天应显示日光窗景。");
                habitat.ApplyLocalLighting(TimeSpan.FromHours(19));
                Check(lamps.enabled && Mathf.Abs(lamps.color.a - .5f) <= 1f / 255f, "天色应随黄昏连续渐变。");
                habitat.ApplyLocalLighting(TimeSpan.Zero);
                Check(lamps.color.a == 1 && lamps.sortingOrder < Habitat.Order(1), "夜景应在家具后方完整显示。");
                foreach (var obj in scene.objects)
                {
                    var prop = root.transform.Find(obj.kind).GetComponent<SpriteRenderer>();
                    Check(prop.sprite && prop.sprite.texture.filterMode == FilterMode.Point &&
                        Mathf.Approximately(prop.sprite.pixelsPerUnit, scene.pixelsPerUnit) &&
                        prop.sortingOrder == Habitat.Order(obj.y), "家具贴图或遮挡顺序有误：" + obj.kind);
                }
                Check(!habitat.Grid.IsOpen(new Vector2(.25f, 3.25f)) &&
                    !habitat.Grid.IsOpen(new Vector2(-8.25f, -4.75f)), "后墙与沙发底座应阻挡行走。");

                var entry = habitat.FindPoint("home.entry.mat");
                Check(entry != null, "缺少可返回的玄关。");
                var requiredKinds = new HashSet<string> { "entry", "window", "bed", "scratch", "food", "water", "litter", "rug" };
                foreach (var point in habitat.Points)
                {
                    Check(!string.IsNullOrEmpty(point.label) && habitat.Grid.IsOpen(point.Position), "交互位置有误：" + point.id);
                    if (!Mathf.Approximately(point.y, entry.y)) continue;
                    requiredKinds.Remove(point.kind);
                    if (point != entry)
                        Check(habitat.Grid.Path(entry.Position, point.Position, step => step == Vector2Int.right).Count > 0,
                            "每个主要设施均需保留示例宠物可行走的横向通道：" + point.id);
                }
                Check(requiredKinds.Count == 0, "主要通道缺少住宅设施。");
                CheckReservedDetour(habitat);
                var water = habitat.FindPoint("home.water.blue");
                Check(habitat.TryReserveReachable("pet-a", "water", entry.Position, step => step.x > 0, null,
                    out var target, out var route) && target == water && route.Count > 0, "没有找到可达的饮水位置。");
                Check(!habitat.TryReserve("pet-b", water.id) && habitat.IsAvailable("pet-a", water.id),
                    "多只宠物同时占用了同一个水碗。");
                Check(!habitat.TryReserveReachable("pet-a", "entry", water.Position, step => step.x > 0, null,
                    out _, out _) && !habitat.IsAvailable("pet-b", water.id), "预约失败不应清空已有预约。");
                Check(habitat.TryReserveReachable("pet-a", "water", water.Position, null, null,
                    out _, out var arrived) && arrived.Count == 0, "宠物已在目标时应当直接开始交互。");
                habitat.Release("pet-a");
                Check(habitat.TryReserve("pet-b", water.id), "释放后资源应恢复可用。");
                Check(!habitat.TryReserveReachable("pet-c", "food", entry.Position, step => step.x > 0,
                    at => at.x > -5 || at.x < -6, out _, out _), "狭路被其他宠物占用时不应规划穿透路径。");

                habitat.Load("orchard");
                Check(habitat.SceneId == "orchard" && habitat.FindPoint(water.id) == null, "换景后旧资源仍可预约。");
                habitat.Load("meadow");
                Check(habitat.Grid != null && habitat.Width > 0, "草地场景加载失败。");
                habitat.Load("home");
                Check(habitat.IsAvailable("pet-a", water.id), "重新载入住宅时未释放过期预约。");
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }
    }
}
