#if HABITAT_REVIEW
using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;

namespace AnimalTwin
{
    // Exercises the same camera actions used by the HUD in a real player with a disposable account.
    public sealed class NativeFocusReview : MonoBehaviour
    {
        readonly string scenario = Environment.GetEnvironmentVariable("TWIN_REVIEW_FOCUS");
        readonly string output = Environment.GetEnvironmentVariable("TWIN_REVIEW_OUTPUT");
        WorldClient client;
        Camera cameraView;
        PetBehaviour cat, dog;
        double deadline;

        IEnumerator Start()
        {
            Application.runInBackground = true;
            deadline = Time.realtimeSinceStartupAsDouble + 45;
            client = GetComponent<WorldClient>();
            var run = Review();
            while (true)
            {
                object next;
                try { if (!run.MoveNext()) break; next = run.Current; }
                catch (Exception error) { Debug.LogException(error); Application.Quit(2); yield break; }
                yield return next;
            }
            Debug.Log("HOME_FOCUS_OK " + scenario + " " + Screen.width + "x" + Screen.height);
            Application.Quit(0);
        }

        IEnumerator Review()
        {
            while (true)
            {
                Check(Time.realtimeSinceStartupAsDouble < deadline, "Timed out loading residents");
                var actors = FindObjectsOfType<PetBehaviour>();
                cat = actors.FirstOrDefault(p => p.Routine?.species == "cat");
                dog = actors.FirstOrDefault(p => p.Routine?.species == "dog");
                if (cat && dog && cat.Player.Current != null && dog.Player.Current != null &&
                    client.FramedPetCount > 0) break;
                yield return null;
            }
            cameraView = FindObjectOfType<Camera>();
            yield return new WaitForSecondsRealtime(2.4f);
            if (scenario == "far")
            {
                Check(client.FramedPetCount == 1, "Distant pets were fitted together");
                var other = client.CameraAnchorId == cat.Id ? dog : cat;
                var catEnd = cat.Routine.endsUtc;
                var dogEnd = dog.Routine.endsUtc;
                client.FocusPet(other.Id);
                yield return new WaitForSecondsRealtime(2.4f);
                Check(client.CameraAnchorId == other.Id && client.FramedPetCount == 1, "Could not switch focus");
                Measure(other);
                Check(cat.Routine.endsUtc == catEnd && dog.Routine.endsUtc == dogEnd, "Camera interrupted a routine");
                client.ShowWholeHabitat();
                yield return new WaitForSecondsRealtime(1.4f);
                Check(client.CameraIsOverview, "Whole-house mode unavailable");
                client.ReturnToPets();
                yield return new WaitForSecondsRealtime(2.4f);
                Check(!client.CameraIsOverview && client.CameraAnchorId == other.Id, "Failed to restore close view");
            }
            else if (scenario == "outside")
            {
                Check(!dog.VisibleSprite && dog.ActivityText == "随家人外出", "Dog should be out");
                client.FocusPet(dog.Id);
                yield return new WaitForSecondsRealtime(3);
                Check(client.CameraAnchorId == cat.Id && client.FramedPetCount == 1, "Camera stayed on an empty doorway");
                Measure(cat);
            }
            else
            {
                Check(client.FramedPetCount == 2, "Both nearby pets should be in frame");
                if (scenario == "standing")
                {
                    foreach (var actor in new[] { cat, dog })
                    {
                        actor.Autonomous = false;
                        actor.Perform(actor.Player.Match("idle", "right"));
                    }
                    while (cat.Player.Current?.actionId != "idle" || dog.Player.Current?.actionId != "idle")
                    {
                        Check(Time.realtimeSinceStartupAsDouble < deadline, "Stand-up transition did not finish");
                        yield return null;
                    }
                    Check(Mathf.Abs(cat.ObservationPosition.y - dog.ObservationPosition.y) < .12f,
                        "Standing size comparison requires the same ground level");
                    var catHeight = Measure(cat);
                    var dogHeight = Measure(dog);
                    Check(catHeight >= 100 && dogHeight >= 135, "Standing pets should be larger than the previous release");
                    Check(dogHeight / catHeight >= 1.3f && dogHeight / catHeight <= 1.65f,
                        "The standing beagle and cat have implausible relative sizes");
                }
                else
                {
                    Check(cat.Routine.current == "sleep" && dog.Routine.current == "sleep",
                        "Both saved sleepers should resume their original activity");
                    while (cat.Player.Current?.actionId != "sleep" || dog.Player.Current?.actionId != "sleep")
                    {
                        Check(Time.realtimeSinceStartupAsDouble < deadline, "Sleep poses did not settle");
                        yield return null;
                    }
                    var minHeight = 32 * Screen.height / 720f;
                    Check(Measure(cat) >= minHeight && Measure(dog) >= minHeight, "Sleeping silhouette too small");
                }
            }
            yield return new WaitForEndOfFrame();
            NativeHomeReview.SaveScreenshot(Path.Combine(output, scenario + ".png"));
        }

        // Measure the opaque part of the current approved frame, excluding transparent atlas padding.
        float Measure(PetBehaviour pet)
        {
            var visible = pet.VisibleSprite;
            var sprite = visible.sprite;
            var source = sprite.texture;
            var rect = sprite.rect;
            var copy = RenderTexture.GetTemporary(source.width, source.height, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var tile = new Texture2D((int)rect.width, (int)rect.height, TextureFormat.RGBA32, false);
            try
            {
                Graphics.Blit(source, copy);
                RenderTexture.active = copy;
                tile.ReadPixels(rect, 0, 0);
                var pixels = tile.GetPixels32();
                Vector2 lo = Vector2.positiveInfinity, hi = Vector2.negativeInfinity;
                for (int i = 0; i < pixels.Length; i++)
                {
                    if (pixels[i].a < 96) continue;
                    var pos = new Vector2(i % tile.width + .5f, i / tile.width + .5f);
                    var point = visible.transform.TransformPoint((pos - sprite.pivot) / sprite.pixelsPerUnit);
                    Vector2 screen = cameraView.WorldToScreenPoint(point);
                    lo = Vector2.Min(lo, screen); hi = Vector2.Max(hi, screen);
                }
                Check(cameraView.pixelRect.Contains(lo) && cameraView.pixelRect.Contains(hi), "Pet cropped or under HUD");
                float height = hi.y - lo.y + 1;
                Debug.Log($"HOME_SILHOUETTE {scenario} {pet.Routine.species} {pet.Player.Current.actionId} {height:F1}px");
                return height;
            }
            finally { RenderTexture.active = previous; RenderTexture.ReleaseTemporary(copy); Destroy(tile); }
        }

        static void Check(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }
    }
}
#endif
