using System;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace AnimalTwin.Editor
{
    // Explicit live-server integration check. No accounts or assets are synthesized by this test.
    [InitializeOnLoad]
    public static class HabitatSmoke
    {
        const string Requested = "AnimalTwin.LiveSmoke";
        static HabitatSmoke()
        {
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(Requested, false))
                    EditorApplication.delayCall += Verify;
            };
        }
        public static void Run()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TWIN_TEST_EMAIL")) ||
                string.IsNullOrEmpty(Environment.GetEnvironmentVariable("TWIN_TEST_PASSWORD")))
                throw new ArgumentException("Set TWIN_TEST_EMAIL and TWIN_TEST_PASSWORD to the temporary test account.");
            HabitatBuild.Prepare();
            EditorSceneManager.OpenScene("Assets/Scenes/Habitat.unity");
            SessionState.SetBool(Requested, true);
            EditorApplication.EnterPlaymode();
        }
        static async void Verify()
        {
            SessionState.SetBool(Requested, false);
            int code = 1;
            try
            {
                var client = UnityEngine.Object.FindObjectOfType<WorldClient>();
                if (!client) throw new Exception("The habitat scene has no account controller.");
                await client.Connect(Environment.GetEnvironmentVariable("TWIN_TEST_ORIGIN") ?? "http://127.0.0.1:8000",
                    Environment.GetEnvironmentVariable("TWIN_TEST_EMAIL"), Environment.GetEnvironmentVariable("TWIN_TEST_PASSWORD"));
                var residents = UnityEngine.Object.FindObjectsOfType<PetBehaviour>();
                if (residents.Length == 0) throw new Exception("Place a pet with an approved multi-frame animation in the test account's world.");
                var subject = residents.FirstOrDefault(p => p.Player.Library.Any(c => c.startPose == "standing" && c.frameCount > 1));
                if (!subject) throw new Exception("Test world needs a multi-frame clip starting in standing pose.");
                int changes = 0; string error = null;
                subject.Player.FrameChanged += (clip, index) => changes++;
                subject.Player.Message += msg => error = msg;
                double deadline = EditorApplication.timeSinceStartup + 65;
                while (changes < 2 && error == null && EditorApplication.timeSinceStartup < deadline) await Task.Yield();
                var sprite = subject.GetComponent<SpriteRenderer>().sprite;
                if (changes < 2 || !sprite) throw new Exception(error ?? "Timed out waiting for frame advancement.");
                foreach (var resident in residents) resident.Autonomous = false;
                var walker = residents.FirstOrDefault(p => p.Player.Library.Any(c => c.actionId == "walk"));
                if (walker)
                {
                    var start = walker.transform.position;
                    bool reachable = false;
                    foreach (var walk in walker.Player.Library.Where(c => c.actionId == "walk"))
                    {
                        var step = walk.direction == "right" ? Vector2.right : walk.direction == "left" ? Vector2.left :
                            walk.direction == "back" ? Vector2.up : Vector2.down;
                        if (walker.Go((Vector2)start + step, false)) { reachable = true; break; }
                    }
                    if (!reachable) throw new Exception("Place the walking test pet at a cell with a free neighbour in its approved direction.");
                    deadline = EditorApplication.timeSinceStartup + 20;
                    while ((walker.transform.position - start).sqrMagnitude < .12f && EditorApplication.timeSinceStartup < deadline)
                        await Task.Yield();
                    if ((walker.transform.position - start).sqrMagnitude < .12f)
                        throw new Exception("Walking frames did not advance world position.");
                    Debug.Log("HABITAT_MOVEMENT_OK pet=" + walker.Id + " travelled=" +
                        (walker.transform.position - start).magnitude.ToString("F2"));
                }
                var sleeper = residents.FirstOrDefault(p => p.Player.Match("curl_up", p.Facing) != null);
                if (sleeper)
                {
                    var curl = sleeper.Player.Match("curl_up", sleeper.Facing);
                    var route = PoseRouter.Find(sleeper.Player.Current, "standing", curl, sleeper.Player.Library);
                    if (route != null && route.Count > 1)
                    {
                        var observed = new System.Collections.Generic.List<string>();
                        sleeper.Player.FrameChanged += (step, frame) =>
                        {
                            if (frame == 0 && (observed.Count == 0 || observed.Last() != step.actionId)) observed.Add(step.actionId);
                        };
                        sleeper.Perform(curl);
                        deadline = EditorApplication.timeSinceStartup + 40;
                        while ((sleeper.Player.Current != curl || sleeper.Player.Frame < 1) &&
                            EditorApplication.timeSinceStartup < deadline) await Task.Yield();
                        int previous = -1;
                        foreach (var step in route)
                        {
                            int at = observed.IndexOf(step.actionId, previous + 1);
                            if (at < 0) throw new Exception("Live pose transition skipped " + step.actionId);
                            previous = at;
                        }
                        Debug.Log("HABITAT_TRANSITIONS_OK " + string.Join(" -> ", observed));
                    }
                }
                Debug.Log("HABITAT_LIVE_OK residents=" + residents.Length + " pet=" + subject.Id +
                    " clip=" + subject.Player.Current.Key + " size=" + sprite.rect.size);
                if (Environment.GetEnvironmentVariable("TWIN_TEST_RENDER") == "1") Capture(subject);
                await VerifyWorldConflict(client);
                code = 0;
            }
            catch (Exception error) { Debug.LogError(error); code = 1; }
            finally { EditorApplication.Exit(code); }
        }
        static async Task VerifyWorldConflict(WorldClient client)
        {
            using (var other = new WorldApi(Environment.GetEnvironmentVariable("TWIN_TEST_ORIGIN") ?? "http://127.0.0.1:8000"))
            {
                await other.SignIn(Environment.GetEnvironmentVariable("TWIN_TEST_EMAIL"), Environment.GetEnvironmentVariable("TWIN_TEST_PASSWORD"));
                var initial = await other.World();
                try
                {
                    var remote = WorldMerge.Copy(initial);
                    remote.pets[0].x += .125f;
                    await other.Save(remote);
                    bool stale = false;
                    try { await client.SwitchHabitat(); } catch (WorldConflictException) { stale = true; }
                    if (!stale) throw new Exception("Stale client save did not report a revision conflict.");
                    await client.ResolveConflict(true);
                    var merged = await other.World();
                    if (merged.scene == initial.scene) throw new Exception("Merged world lost the local scene edit.");
                    await client.Disconnect();
                    Debug.Log("HABITAT_MERGE_OK stale save paused; explicit merge preserved the edited scene");
                }
                finally
                {
                    // This integration check runs against a designated test account with temporary placements.
                    // Restore only from the most recent revision read by this test.
                    await other.World();
                    await other.Save(initial);
                    await other.SignOut();
                }
            }
        }
        static void Capture(PetBehaviour subject)
        {
            var camera = UnityEngine.Object.FindObjectOfType<Camera>();
            var target = RenderTexture.GetTemporary(1000, 620, 16, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var image = new Texture2D(1000, 620, TextureFormat.RGB24, false);
            try
            {
                camera.orthographicSize = 3.7f;
                camera.transform.position = subject.transform.position + Vector3.back * 10;
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
                image.Apply();
                System.IO.File.WriteAllBytes("Logs/habitat-smoke.png", image.EncodeToPNG());
            }
            finally
            {
                camera.targetTexture = null; RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target); UnityEngine.Object.Destroy(image);
            }
        }
    }
}
