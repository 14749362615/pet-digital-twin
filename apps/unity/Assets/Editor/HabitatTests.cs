using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AnimalTwin.Editor
{
    public static class HabitatTests
    {
        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

        static void CheckChineseLabels()
        {
            var resource = Resources.Load<TextAsset>("HabitatActionLabels");
            Check(resource != null, "缺少客户端动作名称资源。");
            var catalog = JsonUtility.FromJson<HabitatLabels.Catalog>(resource.text);
            Check(catalog?.actions != null && catalog.actions.Length > 0, "客户端动作名称为空。");
            var ids = new HashSet<string>();
            foreach (var entry in catalog.actions)
            {
                Check(entry != null && !string.IsNullOrWhiteSpace(entry.id) && ids.Add(entry.id),
                    "动作名称资源中存在空白或重复的动作标识。");
                Check(!string.IsNullOrWhiteSpace(entry.label) && HabitatLabels.Action(entry.id) == entry.label,
                    "客户端显示的动作名称与词表不一致：" + entry.id);
            }
            Check(HabitatLabels.Action("future_species_action") == "未知动作", "尚未收录的动作应显示中文提示。");
            Check(HabitatLabels.Direction("front") == "正面" && HabitatLabels.Direction("back") == "背面" &&
                HabitatLabels.Direction("left") == "向左" && HabitatLabels.Direction("right") == "向右",
                "动作朝向与观察视角不符。");
            Check(HabitatLabels.Scene("meadow") == "林间草地" && HabitatLabels.Scene("orchard") == "果园",
                "场景名称与地图不符。");
            Check(HabitatLabels.Direction("future_direction") == "未知朝向" &&
                HabitatLabels.Scene("future_scene") == "未知场景", "未知标识应显示对应的中文提示。");
        }

        static void CheckChineseErrors()
        {
            var login = ClientErrors.RequestFailure(401, true);
            var expired = ClientErrors.RequestFailure(401, false);
            Check(login.Contains("密码") && expired.Contains("重新登录") &&
                login.Contains("401") && expired.Contains("401"), "登录失败应与会话失效区分。");
            var limited = ClientErrors.RequestFailure(429, false);
            Check(limited.Contains("429") && limited.Contains("稍后"), "限流应保留状态码及重试提示。");
            Check(ClientErrors.RequestFailure(0, false).Contains("服务器"), "无法建立连接时应提示检查服务器。");
            const string fallback = "当前操作失败，请稍后重试。";
            Check(ClientErrors.ForDisplay(new Exception("untrusted remote diagnostic"), fallback) == fallback,
                "服务端和框架的原始错误可能含有私有信息，应显示本地提示。");
            var conflict = ClientErrors.ForDisplay(new WorldConflictException(), fallback);
            Check(conflict.Contains("412") && conflict.Contains("合并"), "保存冲突应提示可用的处理方式。");
        }

        static ClipDefinition Fixture(string name, string start, string end, string mode)
        {
            return new ClipDefinition { actionId = name, direction = "right", startPose = start,
                endPose = end, loopMode = mode, schemaVersion = 1, petId = "test", version = 2,
                rows = 2, columns = 2, frameWidth = 8, frameHeight = 8, frameCount = 4,
                durationsMs = new[] { 80, 100, 110, 90 }, pixelsPerUnit = 8, atlasSha256 = new string('a', 64) };
        }
        public static void Run()
        {
            HabitatBuild.Prepare();
            HomeSceneTests.Run();
            PetDisplayScaleTests.Run();
            HabitatCameraTests.Run();
            CheckChineseLabels();
            CheckChineseErrors();
            var idle = Fixture("idle", "standing", "standing", "loop");
            var sit = Fixture("sit_down", "standing", "sitting", "transition");
            var lie = Fixture("lie_down", "sitting", "lying", "transition");
            var curl = Fixture("curl_up", "lying", "curled", "transition");
            var sleep = Fixture("sleep", "curled", "curled", "loop");
            var all = new List<ClipDefinition> { sleep, curl, idle, sit, lie };
            var plan = PoseRouter.Find(idle, "standing", sleep, all);
            Check(plan != null && plan.Count == 4 && plan[0] == sit && plan[3] == sleep, "Rest transition route.");
            lie.allowedNext = new[] { "wake_up" };
            Check(PoseRouter.Find(idle, "standing", sleep, all) == null, "Disallowed transition must be unavailable.");
            var link = new ClipLink { action = "idle", direction = "right", version = 2, sheet_sha256 = idle.atlasSha256 };
            idle.Validate("test", link);
            Check(Mathf.Approximately(idle.Seconds, .38f) && idle.FrameRect(0).y == 8 &&
                idle.FrameRect(3).x == 8 && idle.FrameRect(3).y == 0, "Frame duration and top-row atlas layout.");
            bool failed = false; try { idle.Validate("wrong", link); } catch (FormatException) { failed = true; }
            Check(failed, "Cross-pet metadata must fail validation.");
            failed = false;
            try { AtlasStore.CheckPng(new byte[60], idle.atlasSha256, 16, 16); } catch (InvalidDataException) { failed = true; }
            Check(failed, "Invalid atlas must fail decode checks.");
            var floor = new WalkGrid(10, 8);
            var obstacle = new Rect(-1, -1, 2, 2); floor.Block(obstacle);
            var path = floor.Path(new Vector2(-3, 0), new Vector2(3, 0));
            Check(path.Count > 12, "Path must detour around tree trunks.");
            foreach (var cell in path) Check(!obstacle.Contains(cell), "Path intersects blocked cell.");
            var oneSide = floor.Path(new Vector2(3, 2), new Vector2(-3, 2), step => step == Vector2Int.right);
            Check(oneSide.Count == 0, "Missing walking directions must not cause mirrored or backwards movement.");
            Check(!obstacle.Contains(floor.Safe(Vector2.zero)), "Blocked spawn should snap to navigable ground.");
            var saved = new Vector2(2.17f, 1.12f);
            Check(floor.Restore(saved) == saved, "A walkable saved position should survive login precisely.");
            Check((floor.Restore(saved, p => (p - saved).sqrMagnitude >= 1) - saved).sqrMagnitude >= 1,
                "Co-located pets should restore on neighbouring clear ground.");
            failed = false;
            try { using (var api = new WorldApi("http://example.org")) {} } catch (ArgumentException) { failed = true; }
            Check(failed, "Cleartext sessions must be local.");
            using (var local = new WorldApi("http://127.0.0.1:8000")) {}
            var initial = new WorldState { scene = "meadow", pets = new[] {
                new Placement { pet_id = "cat", x = 1, direction = "right" },
                new Placement { pet_id = "gone", direction = "left" }
            }};
            var localEdit = WorldMerge.Copy(initial); localEdit.pets = new[] { localEdit.pets[0] };
            localEdit.pets[0].x = 2;
            var server = new WorldState { scene = "orchard", pets = new[] {
                new Placement { pet_id = "cat", x = 1, direction = "left" },
                new Placement { pet_id = "gone" }, new Placement { pet_id = "dog" }
            }};
            var merged = WorldMerge.Resolve(initial, localEdit, server, new HashSet<string> { "cat", "dog", "gone" });
            WorldRoutineMergeTests.Run();
            var cat = Array.Find(merged.pets, p => p.pet_id == "cat");
            Check(merged.scene == "orchard" && merged.pets.Length == 2 && cat.x == 2 && cat.direction == "left" &&
                Array.Exists(merged.pets, p => p.pet_id == "dog"), "Three-way merge must preserve independent edits and removals.");
            Debug.Log("HABITAT_TESTS_OK: pose constraints, atlas layout, timing, identity, integrity, navigation, transport, Chinese labels and errors");
        }
    }
}
