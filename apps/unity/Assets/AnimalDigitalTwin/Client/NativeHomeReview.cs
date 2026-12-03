#if HABITAT_REVIEW
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace AnimalTwin
{
    // Only included in the review build. The test account starts with two pending activities.
    public sealed class NativeHomeReview : MonoBehaviour
    {
        readonly HashSet<PetBehaviour> observed = new HashSet<PetBehaviour>();
        readonly Dictionary<string, int> progress = new Dictionary<string, int>();
        static readonly string[] CatChain = { "eat", "groom", "watch" };
        static readonly string[] DogChain = { "door_wait", "outing", "return_home", "drink", "rest" };
        string output, followSpecies;
        bool choseCamera;
        bool sawFaceWash;
        double started, finish;

        void Awake()
        {
            output = Environment.GetEnvironmentVariable("TWIN_REVIEW_OUTPUT");
            followSpecies = Environment.GetEnvironmentVariable("TWIN_REVIEW_FOLLOW");
            choseCamera = string.IsNullOrEmpty(followSpecies);
            if (string.IsNullOrEmpty(output)) { enabled = false; return; }
            Directory.CreateDirectory(output);
            Application.runInBackground = true;
            QualitySettings.vSyncCount = 0;
            int fps = int.Parse(Environment.GetEnvironmentVariable("TWIN_REVIEW_FPS") ?? "60");
            Application.targetFrameRate = fps;
            Debug.Log("HOME_NATIVE_TARGET_FPS " + fps);
            started = Time.realtimeSinceStartupAsDouble;
        }

        void Update()
        {
            if (progress.Count < 2)
                foreach (var actor in FindObjectsOfType<PetBehaviour>())
                    if (actor.Routine != null && observed.Add(actor)) Observe(actor);
            if (!choseCamera && progress.Count == 2 && GetComponent<WorldClient>().FramedPetCount > 0)
                foreach (var actor in observed)
                    if (actor.Routine.species == followSpecies)
                    {
                        GetComponent<WorldClient>().FocusPet(actor.Id);
                        choseCamera = true;
                        break;
                    }
            if (finish > 0 && Time.realtimeSinceStartupAsDouble >= finish)
            {
                Debug.Log("HOME_NATIVE_CHAINS_OK");
                enabled = false;
                Application.Quit(0);
            }
            else if (Time.realtimeSinceStartupAsDouble - started > 160)
            {
                foreach (var p in observed)
                    Debug.LogError("HOME_NATIVE_TIMEOUT " + p.Routine.species + " " + p.ActivityText + " " +
                        p.Routine.current + "/" + p.Routine.pending + " " + p.transform.position);
                enabled = false;
                Application.Quit(2);
            }
        }

        void Observe(PetBehaviour actor)
        {
            string species = actor.Routine.species;
            string[] chain = species == "cat" ? CatChain : DogChain;
            long offset = 0;
            double entered = 0;
            bool jumped = false;
            progress[species] = 0;
            actor.UtcNowOverride = () =>
            {
                long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds() + offset;
                if (entered > 0 && !jumped && progress[species] < chain.Length &&
                    Time.realtimeSinceStartupAsDouble - entered > 4 && actor.Routine.endsUtc > now &&
                    (species != "cat" || actor.Routine.current != "groom" || sawFaceWash))
                {
                    offset += actor.Routine.endsUtc - now;
                    now = actor.Routine.endsUtc;
                    jumped = true;
                }
                return now;
            };
            if (species == "cat")
                actor.Player.FrameChanged += (clip, frame) =>
                {
                    if (clip.actionId != "wash_face" || frame != 3 || sawFaceWash) return;
                    sawFaceWash = true;
                    Debug.Log("HOME_NATIVE_FACE_WASH_OK");
                    StartCoroutine(Capture("cat-wash-face", 0));
                };
            actor.ActivityEntered += activity =>
            {
                int index = progress[species];
                Debug.Log("HOME_NATIVE_ENTER " + species + " " + activity + " clip=" +
                    actor.Player.Current?.actionId + " point=" + actor.Routine.targetId +
                    " rng=" + actor.Routine.rng + " at=" + actor.transform.position);
                if (index >= chain.Length) return;
                if (activity != chain[index])
                {
                    Debug.LogError("HOME_NATIVE_UNEXPECTED expected=" + chain[index] + " observed=" + activity);
                    enabled = false;
                    Application.Quit(2);
                    return;
                }
                progress[species]++;
                jumped = false;
                entered = Time.realtimeSinceStartupAsDouble;
                StartCoroutine(Capture(species + "-" + index + "-" + activity));
                if (progress.TryGetValue("cat", out int cat) && cat == CatChain.Length &&
                    progress.TryGetValue("dog", out int dog) && dog == DogChain.Length)
                    finish = Time.realtimeSinceStartupAsDouble + 2;
            };
        }

        System.Collections.IEnumerator Capture(string name, float delay = 1.3f)
        {
            if (delay > 0) yield return new WaitForSecondsRealtime(delay);
            yield return new WaitForEndOfFrame();
            SaveScreenshot(Path.Combine(output, name + ".png"));
        }

        internal static void SaveScreenshot(string path)
        {
            var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            try
            {
                image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
                image.Apply();
                File.WriteAllBytes(path, image.EncodeToPNG());
            }
            finally { Destroy(image); }
        }
    }
}
#endif
