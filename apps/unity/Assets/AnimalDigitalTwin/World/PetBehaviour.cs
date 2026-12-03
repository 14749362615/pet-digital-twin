using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AnimalTwin
{
    public sealed partial class PetBehaviour : MonoBehaviour
    {
        public PetPlayer Player { get; private set; }
        public RoutineState Routine { get; private set; }
        public string Id { get; private set; }
        public string Facing => Player.Current?.direction ?? savedFacing;
        public SpriteRenderer VisibleSprite => doorPet && doorPet.enabled ? doorPet : sprite && sprite.enabled ? sprite : null;
        public bool AwayFromHabitat => Routine?.current == "outing" && !(doorPet && doorPet.enabled);
        float? customScale;
        float AtlasScale => Player ? Player.DisplayScale : 1f;
        public float ObservationScale => customScale ?? AtlasScale;
        public void SetDisplayScale(float absolute)
        {
            if (float.IsNaN(absolute) || float.IsInfinity(absolute)) return;
            customScale = Mathf.Clamp(absolute, PetPlayer.MinDisplayScale, PetPlayer.MaxDisplayScale);
            ResizePresentation();
        }
        public Vector2 ObservationPosition => doorPet && doorPet.enabled ? doorPet.transform.position : transform.position;
        public IPetActivitySource ActivitySource { get; set; }
        public Action Changed;
        Func<long> clockOverride;
        int sampledFrame = -1;
        long sampledUtc;
        public Func<long> UtcNowOverride
        {
            get => clockOverride;
            set { clockOverride = value; sampledFrame = -1; }
        }
        public event Action<string> ActivityEntered;
        public const float Clearance = .75f;

        public bool Autonomous
        {
            get => autonomous;
            set
            {
                if (autonomous == value) return;
                autonomous = value;
                if (!value && Routine != null) StopRoutine();
                nextDecision = Time.unscaledTime + 1;
            }
        }

        bool autonomous = true, manualWalk, restoring;
        long clockStart, restoreUntil, checkpoint, previousTick;
        double monotonicStart;
        long Now
        {
            get
            {
                if (sampledFrame != Time.frameCount)
                {
                    sampledFrame = Time.frameCount;
                    sampledUtc = clockOverride?.Invoke() ?? clockStart + (long)(Time.realtimeSinceStartupAsDouble - monotonicStart);
                }
                return sampledUtc;
            }
        }
        float manualUntil, nextDecision;
        int requestedSteps;
        DateTimeOffset lastObservation;
        string savedFacing, gait = "walk";
        Habitat map;
        Func<Dictionary<string, PetBehaviour>.ValueCollection> companions;
        readonly Dictionary<string, ClipDefinition> walks = new Dictionary<string, ClipDefinition>();
        readonly Dictionary<string, ClipDefinition> runs = new Dictionary<string, ClipDefinition>();
        Queue<Vector2> travel = new Queue<Vector2>();
        readonly ReservedDetour detour = new ReservedDetour();
        Func<Vector2, Queue<Vector2>> routeToGoal;
        SpriteRenderer sprite;
        public string ActivityText
        {
            get
            {
                if (restoring) return "正在恢复离开期间的活动";
                if (manualWalk) return "前往指定位置";
                if (Time.unscaledTime < manualUntil) return "执行指定动作";
                if (!Autonomous) return "自主活动已暂停";
                if (Routine != null && !string.IsNullOrEmpty(Routine.pending))
                {
                    var point = map.FindPoint(Routine.targetId ?? "");
                    if (travel.Count > 0 && point != null) return "正在前往" + point.label;
                    return "准备" + RoutineEngine.Label(Routine.pending);
                }
                return Routine?.current == "outing" ? "随家人外出" : RoutineEngine.Label(Routine?.current);
            }
        }

        public void Bind(Placement placement, string species, PetPlayer player, Habitat habitat,
            Func<Dictionary<string, PetBehaviour>.ValueCollection> peers)
        {
            Id = placement.pet_id; savedFacing = placement.direction; Player = player; map = habitat; companions = peers;
            routeToGoal = RouteTo;
            clockStart = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            monotonicStart = Time.realtimeSinceStartupAsDouble;
            sprite = GetComponent<SpriteRenderer>();
            ResizePresentation();
            foreach (var clip in Player.Library)
                if (clip.actionId == "walk") walks[clip.direction] = clip;
                else if (clip.actionId == "run") runs[clip.direction] = clip;
            bool saved = RoutineEngine.IsValid(placement.routine, species, Now);
            Routine = saved ? placement.routine : RoutineEngine.Create(species, Id, Now, (int)HabitatLocalClock.LocalNow.Offset.TotalMinutes);
            if (!saved && habitat.SceneId == "home")
                transform.position = map.Grid.Safe(new Vector2(transform.position.x, -.75f), HasRoom);
            Player.Started += ClipStarted;
            Player.Completed += ClipCompleted;
            Player.Failed += PlaybackFailed;
            restoring = saved;
            restoreUntil = Now;
            checkpoint = Now;
            if (!saved)
            {
                Player.Request(Player.Match("idle", Facing) ?? Player.Library.FirstOrDefault(c => c.startPose == "standing"), 0, false);
                Changed?.Invoke();
            }
        }

        public void Relocate()
        {
            travel.Clear(); manualWalk = false; requestedSteps = 0; plannedClip = null; approach = null;
            map.Release(Id); ResetPresentation();
            var at = (Vector2)transform.position;
            if (map.SceneId == "home") at.y = -.75f;
            transform.position = map.Grid.Safe(at, HasRoom);
            RoutineEngine.Accrue(Routine, Now); RoutineEngine.ClearPending(Routine); Routine.targetId = "";
            if (map.SceneId != "home" && IndoorOnly(Routine.current)) RoutineEngine.Interrupt(Routine, Now);
            restoring = !string.IsNullOrEmpty(Routine.current); restoreUntil = Now;
            resumingPose = false; nextDecision = Time.unscaledTime + .5f;
            Changed?.Invoke();
        }

        bool HasRoom(Vector2 at)
        {
            foreach (var peer in companions())
                if (peer && peer != this && !peer.outside && ((Vector2)peer.transform.position - at).sqrMagnitude < Clearance * Clearance)
                    return false;
            return true;
        }
        bool At(Vector2 location) => ((Vector2)transform.position - location).sqrMagnitude <= .13f;
        static string Direction(Vector2 d) => Mathf.Abs(d.x) > Mathf.Abs(d.y) ?
            (d.x < 0 ? "left" : "right") : (d.y > 0 ? "back" : "front");
        ClipDefinition Locomotion(Vector2 step)
        {
            string facing = Direction(step);
            if (gait == "run" && runs.TryGetValue(facing, out var run)) return run;
            return walks.TryGetValue(facing, out var walk) ? walk : null;
        }

        void StopRoutine()
        {
            RoutineEngine.Interrupt(Routine, Now);
            map.Release(Id);
            travel.Clear(); manualWalk = false;
            plannedClip = null; approach = null; resumingPose = false; requestedSteps = 0;
            restoring = false;
            ResetPresentation(); Changed?.Invoke();
        }

        public void Perform(ClipDefinition clip)
        {
            if (clip == null) return;
            StopRoutine(); manualUntil = Time.unscaledTime + Mathf.Max(5f, clip.Seconds + 1);
            Player.Request(clip, 10, false);
        }

        public bool Go(Vector2 destination, bool running)
        {
            var oldGait = gait;
            gait = running ? "run" : "walk";
            var route = RouteTo(destination);
            if (route.Count == 0) { gait = oldGait; return false; }
            StopRoutine();
            manualWalk = true; manualUntil = Time.unscaledTime + 3;
            SetTravel(route);
            return true;
        }

        HashSet<string> Directions()
        {
            var directions = new HashSet<string>();
            foreach (var clip in Player.Library)
                if ((clip.actionId == "walk" || clip.actionId == gait) && !directions.Contains(clip.direction) &&
                    PoseRouter.Find(Player.Current, "standing", clip, Player.Library) != null) directions.Add(clip.direction);
            return directions;
        }
        Queue<Vector2> RouteTo(Vector2 target)
        {
            var directions = Directions();
            return map.Grid.Path(transform.position, target, step => directions.Contains(Direction(step)), HasRoom);
        }
        void SetTravel(Queue<Vector2> steps)
        {
            travel = steps;
            requestedSteps = 0;
            if (steps.Count == 0) return;
            var clip = Locomotion(steps.Peek() - (Vector2)transform.position);
            if (clip != Player.Current || Player.Finished)
            { requestedSteps = steps.Count; Player.Request(clip, manualWalk ? 9 : 1, false); }
        }
        void TravelFrame()
        {
            Vector2 here = transform.position, point = travel.Peek();
            var clip = Locomotion(point - here);
            if (clip == null) { AbandonTrip(); return; }
            if (!HasRoom(point)) { BlockedByPet(); return; }
            if (Player.Current != clip || !Player.Moving)
            {
                if (requestedSteps != travel.Count && Player.Settled && (Player.Current != clip || Player.Finished))
                {
                    if (PoseRouter.Find(Player.Current, "standing", clip, Player.Library) == null) { AbandonTrip(); return; }
                    requestedSteps = travel.Count;
                    Player.Request(clip, manualWalk ? 9 : 1, false);
                }
                return;
            }
            Vector2 next = Vector2.MoveTowards(here, point, clip.distancePerCycle / clip.Seconds * Player.Speed * Time.deltaTime);
            if (!HasRoom(next)) { BlockedByPet(); return; }
            transform.position = next;
            if (here != next) Changed?.Invoke();
            if (next != point) return;
            detour.PassedCell();
            travel.Dequeue();
            if (travel.Count > 0) return;
            if (manualWalk) { manualWalk = false; manualUntil = Time.unscaledTime + 2; Player.Request(Player.Match("idle", Facing), 9, false); }
            else if (!string.IsNullOrEmpty(Routine.pending)) PresentPending();
            else Player.Request(Player.Match("idle", Facing), 1, false);
        }
        void BlockedByPet()
        {
            if (manualWalk || approach?.Point == null) { AbandonTrip(); return; }
            var result = detour.Blocked(Time.unscaledTime, Id, Routine, map, routeToGoal, out var path);
            if (result == DetourResult.Replanned) SetTravel(path);
            else if (result == DetourResult.Abandon) AbandonTrip();
        }
        void AbandonTrip()
        {
            bool wasManual = manualWalk;
            travel.Clear(); manualWalk = false; plannedClip = null; requestedSteps = 0;
            map.Release(Id); approach = null;
            if (resumingPose) RoutineEngine.Interrupt(Routine, Now);
            resumingPose = false;
            RoutineEngine.ClearPending(Routine);
            nextDecision = Time.unscaledTime + 2f;
            Player.Request(Player.Match("idle", Facing), wasManual ? 9 : 1, false);
            Changed?.Invoke();
        }
        void Update()
        {
            if (Player == null) return;
            long now = Now;
            if (UtcNowOverride == null && previousTick != 0 && now - previousTick > 120 && Autonomous && !restoring)
            {
                // The player may resume after the operating system suspended it.
                map.Release(Id); travel.Clear(); plannedClip = null; approach = null; resumingPose = false;
                ResetPresentation(); restoring = true; restoreUntil = now;
            }
            previousTick = now;
            sprite.sortingOrder = Habitat.Order(transform.position.y) + 1;
            if (ActivitySource != null && ActivitySource.TryRead(Id, out var observation) && observation.ObservedAt > lastObservation)
            {
                lastObservation = observation.ObservedAt;
                var observed = Player.Library.FirstOrDefault(c => c.actionId == observation.Action && c.direction == observation.Direction);
                if (observed != null) Perform(observed);
            }
            if (restoring) { ResumeOffline(); return; }
            AlignLocalDay();
            if (Now >= checkpoint + 60) { RoutineEngine.Accrue(Routine, Now); checkpoint = Now; Changed?.Invoke(); }
            if (travel.Count > 0) { TravelFrame(); return; }
            if (!Autonomous || Time.unscaledTime < manualUntil) return;
            if (plannedClip != null) return;
            if (!string.IsNullOrEmpty(Routine.current) && Now < Routine.endsUtc)
            { AnimateActivity(); return; }
            if (Time.unscaledTime < nextDecision || !Player.Settled) return;
            nextDecision = Time.unscaledTime + .5f;
            ChooseTrip();
        }
        void AlignLocalDay()
        {
            if (clockOverride != null) return;
            int offset = (int)HabitatLocalClock.LocalNow.Offset.TotalMinutes;
            if (Routine.offsetMinutes == offset) return;
            RoutineEngine.RebaseOffset(Routine, Now, offset);
            Changed?.Invoke();
        }
        void OnApplicationFocus(bool focus)
        {
            if (!focus || Routine == null || UtcNowOverride != null) return;
            clockStart = Math.Max(Routine.simulatedUtc, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
            monotonicStart = Time.realtimeSinceStartupAsDouble; sampledFrame = -1;
        }
        public void Retire()
        {
            enabled = false;
            if (map && Id != null) map.Release(Id);
            map = null;
            if (Player) { Player.Started -= ClipStarted; Player.Completed -= ClipCompleted; Player.Failed -= PlaybackFailed; }
        }
        void OnDestroy()
        {
            Retire();
            if (companionArt && companionArt.sprite)
            {
                var artwork = companionArt.sprite;
                var texture = artwork.texture;
                if (Application.isPlaying) { Destroy(artwork); Destroy(texture); }
                else { DestroyImmediate(artwork); DestroyImmediate(texture); }
            }
        }
    }
}
