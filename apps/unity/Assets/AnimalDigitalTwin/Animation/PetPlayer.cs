using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AnimalTwin
{
    [RequireComponent(typeof(SpriteRenderer))]
    public sealed class PetPlayer : MonoBehaviour
    {
        sealed class Intent { public ClipDefinition Clip; public int Priority; }
        readonly List<Intent> intents = new List<Intent>();
        readonly Queue<ClipDefinition> route = new Queue<ClipDefinition>();
        public const float MinDisplayScale = .5f, MaxDisplayScale = 10f;
        public List<ClipDefinition> Library { get; private set; }
        // Fixed density used by every sprite in this player's atlas cache.
        public float DisplayScale { get; private set; } = 1;
        public ClipDefinition Current { get; private set; }
        public event Action<ClipDefinition, int> FrameChanged;
        public event Action<ClipDefinition> Completed;
        public event Action<string> Message;
        public float Speed = 1;
        public bool Settled => !loading && route.Count == 0 && intents.Count == 0;
        public bool Moving => Current != null && !finished && !loading && Current.distancePerCycle > 0;
        public bool Finished => !loading && finished;
        public event Action<ClipDefinition> Started;
        public event Action<ClipDefinition> Failed;
        public int Frame { get; private set; }
        SpriteRenderer target;
        Sprite[] frames;
        AtlasStore atlases;
        float elapsed;
        int cycles, activePriority;
        bool loading, finished = true, disposed;
        bool preloading;
        public static float ScaleForSpecies(string species) => species == "cat" ? 1.17f : species == "dog" ? 1.68f : 1f;

        public void Initialize(WorldApi api, List<ClipDefinition> library, string species = null)
        {
            Library = library;
            DisplayScale = ScaleForSpecies(species);
            atlases = new AtlasStore(api, DisplayScale);
            target = GetComponent<SpriteRenderer>();
        }

        public ClipDefinition Match(string action, string direction) =>
            Library.FirstOrDefault(c => c.actionId == action && c.direction == direction) ??
            Library.FirstOrDefault(c => c.actionId == action);

        // A manual request preempts lower-priority plans at the next safe cycle boundary.
        // A displaced loop resumes after a finite action. Equal-priority commands remain FIFO.
        public void Request(ClipDefinition clip, int priority, bool resumeLoop = true)
        {
            if (clip == null || disposed) return;
            if (priority > activePriority)
            {
                route.Clear();
                intents.RemoveAll(i => i.Priority < priority);
                if (resumeLoop && Current != null && Current != clip && Current.loopMode == "loop" && clip.loopMode != "loop")
                    intents.Add(new Intent { Clip = Current, Priority = activePriority });
            }
            if (intents.Count >= 20) { Message?.Invoke("动作队列已满，请等几个动作播放完再添加。"); return; }
            int at = intents.FindIndex(i => i.Priority < priority);
            intents.Insert(at < 0 ? intents.Count : at, new Intent { Clip = clip, Priority = priority });
            if (finished && !loading) Advance();
            else PreloadNext();
        }

        async void PreloadNext()
        {
            if (preloading || Current == null || disposed) return;
            var next = route.Count > 0 ? route.Peek() : intents.Count == 0 ? null :
                PoseRouter.Find(Current, "standing", intents[0].Clip, Library)?.FirstOrDefault();
            if (next == null || next == Current) return;
            if (SheetBytes(next) + SheetBytes(Current) > 24L * 1024 * 1024) return;
            preloading = true;
            try
            {
                await atlases.Get(next);
                if (!disposed) atlases.Trim(Current);
            }
            catch (Exception e)
            {
                if (!disposed) Message?.Invoke("未能预载「" + HabitatLabels.Action(next.actionId) + "」。" +
                    ClientErrors.ForDisplay(e, "请稍后重试。"));
            }
            finally { preloading = false; }
        }
        static long SheetBytes(ClipDefinition clip) => (long)clip.frameWidth * clip.frameHeight * clip.columns * clip.rows * 4;

        void Advance()
        {
            if (loading || disposed) return;
            while (route.Count == 0 && intents.Count > 0)
            {
                var request = intents[0];
                intents.RemoveAt(0);
                var plan = PoseRouter.Find(Current, "standing", request.Clip, Library);
                if (plan == null)
                {
                    Message?.Invoke("当前姿势无法衔接「" + HabitatLabels.Action(request.Clip.actionId) + "」，请在工作室发布所需的过渡动作。");
                    Failed?.Invoke(request.Clip);
                    continue;
                }
                activePriority = request.Priority;
                foreach (var step in plan) route.Enqueue(step);
            }
            if (route.Count > 0) Begin(route.Dequeue());
            else activePriority = 0;
        }
        async void Begin(ClipDefinition clip)
        {
            loading = true;
            try
            {
                var sprites = await atlases.Get(clip);
                if (disposed) return;
                Current = clip; frames = sprites;
                finished = false; elapsed = 0; cycles = 0;
                Render(0);
                Started?.Invoke(clip);
                atlases.Trim(clip);
                PreloadNext();
            }
            catch (Exception e)
            {
                if (!disposed)
                {
                    route.Clear(); finished = true;
                    Message?.Invoke("未能播放「" + HabitatLabels.Action(clip.actionId) + "」。" +
                        ClientErrors.ForDisplay(e, "请重新加载宠物并检查动作资源。"));
                    Failed?.Invoke(clip);
                }
            }
            finally { loading = false; }
        }
        void Render(int index)
        {
            Frame = index;
            target.sprite = frames[index];
            FrameChanged?.Invoke(Current, index);
        }
        void Update()
        {
            if (loading || Library == null) return;
            if (finished) { Advance(); return; }
            elapsed += Mathf.Max(0, Time.deltaTime * Speed);
            while (elapsed >= Current.durationsMs[Frame] / 1000f)
            {
                elapsed -= Current.durationsMs[Frame] / 1000f;
                if (Frame < frames.Length - 1) { Render(Frame + 1); continue; }
                cycles++;
                bool again = Current.loopMode == "loop" ||
                    (Current.loopMode == "finite" && cycles < Mathf.Max(1, Current.loopCount));
                if (again && Settled) { Render(0); continue; }
                finished = true;
                Completed?.Invoke(Current);
                Advance();
                break;
            }
        }
        void OnDestroy() { disposed = true; atlases?.Dispose(); }
    }
}
