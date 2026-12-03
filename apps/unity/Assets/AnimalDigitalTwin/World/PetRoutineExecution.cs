using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AnimalTwin
{
    public sealed partial class PetBehaviour
    {
        sealed class Approach
        {
            public HabitatPoint Point;
            public Vector2? Floor;
            public Queue<Vector2> Steps;
            public ClipDefinition Pose;
        }
        Approach approach;
        ClipDefinition plannedClip;
        bool resumingPose;
        int blockedActivity;
        float retryAt;

        string Site(string activity)
        {
            if (map.SceneId != "home") return "";
            switch (activity)
            {
                case "sleep": case "rest": return "bed";
                case "watch": return "window";
                case "eat": return "food";
                case "drink": return "water";
                case "scratch": return "scratch";
                case "litter": return "litter";
                case "door_wait": case "outing": case "return_home": return "entry";
                case "play": return "rug";
                default: return "";
            }
        }
        static bool IndoorOnly(string id) => id == "eat" || id == "drink" || id == "litter" || id == "scratch" ||
            id == "door_wait" || id == "outing" || id == "return_home";

        static readonly Dictionary<string, string[]> Gestures = new Dictionary<string, string[]> {
            { "sleep", new[] { "sleep", "curl_up", "lying", "lie_down", "sitting", "sit_down" } },
            { "rest", new[] { "lying", "sitting", "lie_down", "sit_down", "idle" } },
            { "watch", new[] { "sitting", "sit_down", "look_around", "idle" } },
            { "eat", new[] { "eat", "sniff", "idle" } }, { "drink", new[] { "drink", "sniff", "idle" } },
            { "groom", new[] { "lick_paw", "groom", "wash_face", "scratch", "sitting", "sit_down", "idle" } },
            { "explore", new[] { "look_around", "sniff", "idle" } },
            { "play", new[] { "play_bow", "jump", "wag_tail", "tail_sway", "idle" } },
            { "scratch", new[] { "knead", "scratch", "idle" } }, { "litter", new[] { "knead", "sit_down", "idle" } },
            { "door_wait", new[] { "sitting", "sit_down", "head_tilt", "idle" } },
            { "outing", new[] { "walk", "idle" } }, { "return_home", new[] { "walk", "idle" } },
        };

        ClipDefinition Gesture(string id, string direction)
        {
            if (!Gestures.TryGetValue(id, out var actions)) return null;
            foreach (string action in actions)
            {
                foreach (var clip in Player.Library.Where(c => c.actionId == action).OrderBy(c => c.direction != direction))
                {
                    // The bowl is authored on the side indicated by the point; an opposite-facing
                    // drinking asset would place the muzzle outside the bowl.
                    if ((id == "eat" || id == "drink") && !string.IsNullOrEmpty(direction) && clip.direction != direction) continue;
                    if (action == "walk" && ((id == "outing" && clip.direction != "left" && clip.direction != "back") ||
                        (id == "return_home" && clip.direction != "right" && clip.direction != "front"))) continue;
                    if (PoseRouter.Find(Player.Current, "standing", clip, Player.Library) != null) return clip;
                }
            }
            return null;
        }

        Approach ForPoint(string id, HabitatPoint point, HashSet<string> directions)
        {
            if (!map.IsAvailable(Id, point.id) || !HasRoom(point.Position)) return null;
            string preferred = id == "outing" ? "left" : id == "return_home" ? "right" :
                string.IsNullOrEmpty(point.facing) ? Facing : point.facing;
            var pose = Gesture(id, preferred);
            if (pose == null) return null;
            var path = new Queue<Vector2>();
            if (!At(point.Position))
            {
                path = map.Grid.Path(transform.position, point.Position, step => directions.Contains(Direction(step)), HasRoom);
                if (path.Count == 0) return null;
            }
            return new Approach { Point = point, Steps = path, Pose = pose };
        }

        Dictionary<string, Approach> Options()
        {
            var result = new Dictionary<string, Approach>();
            gait = "walk";
            var directions = Directions();
            foreach (string id in RoutineEngine.Ids)
            {
                if (Time.unscaledTime < retryAt && blockedActivity == RoutineEngine.Mask(id)) continue;
                if (map.SceneId != "home" && IndoorOnly(id)) continue;
                if (Routine.species == "dog" && (id == "litter" || id == "scratch")) continue;
                if (Routine.species == "cat" && (id == "door_wait" || id == "outing" || id == "return_home")) continue;
                var site = Site(id);
                if (site.Length != 0)
                {
                    var points = map.Points.Where(p => p.kind == site || (id == "rest" && p.kind == "rug"))
                        .OrderBy(p => p.id != Routine.targetId || Routine.current != id)
                        .ThenBy(p => p.kind != site)
                        .ThenBy(p => ((Vector2)transform.position - p.Position).sqrMagnitude);
                    foreach (var point in points)
                    {
                        var option = ForPoint(id, point, directions);
                        if (option == null) continue;
                        result.Add(id, option); break;
                    }
                    if (id == "rest" && !result.ContainsKey(id))
                    {
                        var floor = FloorApproach(id, directions);
                        if (floor != null) result.Add(id, floor);
                    }
                    continue;
                }
                var pose = Gesture(id, Facing);
                if (pose == null) continue;
                if (id == "groom" && map.SceneId == "home" && !ClearFloor(transform.position))
                {
                    var floor = FloorApproach(id, directions);
                    if (floor != null) { result.Add(id, floor); continue; }
                }
                var steps = new Queue<Vector2>();
                if (id == "explore")
                {
                    steps = Roam(directions);
                    if (steps.Count == 0) continue;
                }
                result.Add(id, new Approach { Pose = pose, Steps = steps });
            }
            return result;
        }
        bool ClearFloor(Vector2 at)
        {
            foreach (var point in map.Points)
                if ((at - point.Position).sqrMagnitude < 1.05f * 1.05f) return false;
            return HasRoom(at);
        }
        Approach FloorApproach(string id, HashSet<string> directions)
        {
            var pose = Gesture(id, Facing);
            if (pose == null) return null;
            var steps = map.Grid.NearestPath(transform.position, ClearFloor, step => directions.Contains(Direction(step)),
                HasRoom, out var floor);
            return floor.HasValue ? new Approach { Pose = pose, Floor = floor, Steps = steps } : null;
        }
        Queue<Vector2> Roam(HashSet<string> directions)
        {
            var vectors = new[] { Vector2.left, Vector2.up, Vector2.right, Vector2.down };
            int first = (int)(Routine.rng % vectors.Length);
            for (int i = 0; i < vectors.Length; i++)
            {
                var v = vectors[(first + i) % vectors.Length];
                if (!directions.Contains(Direction(v))) continue;
                var path = map.Grid.Path(transform.position, (Vector2)transform.position + v * 2.5f,
                    step => directions.Contains(Direction(step)), HasRoom);
                if (path.Count > 0) return path;
            }
            return new Queue<Vector2>();
        }
        static int Available(Dictionary<string, Approach> options)
        {
            int mask = 0;
            foreach (string id in options.Keys) mask |= RoutineEngine.Mask(id);
            return mask;
        }
        bool Claim(Approach destination)
        {
            if (destination.Point != null && !map.TryReserve(Id, destination.Point.id)) return false;
            approach = destination;
            detour.NewJourney();
            Routine.targetId = destination.Point?.id ?? "";
            return true;
        }

        void ResumeOffline()
        {
            var options = Options();
            int mask = Available(options);
            // Preserve a just-saved short journey. A longer absence is simulated in
            // bounded intervals at the original event times and rehydrated before display.
            if (string.IsNullOrEmpty(Routine.pending) || restoreUntil - Routine.simulatedUtc > 60)
            {
                if (!RoutineEngine.Advance(Routine, restoreUntil, mask)) return;
            }
            else RoutineEngine.Accrue(Routine, restoreUntil);
            restoring = false;
            AlignLocalDay();
            if (!string.IsNullOrEmpty(Routine.current))
            {
                if (options.TryGetValue(Routine.current, out var resume) && Claim(resume))
                {
                    Vector2? place = resume.Point != null ? (Vector2?)resume.Point.Position : resume.Floor;
                    if (place.HasValue && !At(place.Value)) transform.position = place.Value;
                    resumingPose = true; SetPose(resume.Pose);
                    Changed?.Invoke();
                    return;
                }
                RoutineEngine.Interrupt(Routine, Now);
            }
            Player.Request(Player.Match("idle", Facing) ?? Player.Library.First(c => c.startPose == "standing"), 0, false);
            ChooseTrip();
        }

        void ChooseTrip()
        {
            if (!string.IsNullOrEmpty(Routine.current) && Now < Routine.endsUtc) return;
            // Release an expired spot before choosing. This allows a second pet to
            // claim the bed when its occupant has actually finished sleeping.
            map.Release(Id);
            approach = null;
            var options = Options();
            if (outside && !options.ContainsKey("return_home"))
            { RoutineEngine.Accrue(Routine, Now); return; }
            string goal = RoutineEngine.Choose(Routine, Now, Available(options));
            if (goal == null || !options.TryGetValue(goal, out var chosen)) return;
            if (!Claim(chosen)) { RoutineEngine.ClearPending(Routine); return; }
            if (!outside || goal != "return_home") ResetPresentation();
            Changed?.Invoke();
            if (chosen.Steps.Count != 0) SetTravel(chosen.Steps);
            else PresentPending();
        }
        void PresentPending()
        {
            if (approach == null || !CanEnter()) { AbandonTrip(); return; }
            resumingPose = false;
            SetPose(approach.Pose);
        }
        bool CanEnter()
        {
            if (approach == null) return false;
            if (approach.Floor.HasValue) return At(approach.Floor.Value) && ClearFloor(approach.Floor.Value);
            var point = approach.Point;
            return point == null || (At(point.Position) && HasRoom(point.Position) &&
                map.IsAvailable(Id, point.id) && map.TryReserve(Id, point.id));
        }

        void SetPose(ClipDefinition clip)
        {
            plannedClip = clip;
            if (Player.Current == clip)
            {
                if (clip.loopMode == "transition") { if (Player.Finished) PoseReady(); return; }
                if (!Player.Finished) { PoseReady(); return; }
            }
            Player.Request(clip, 1, false);
        }
        void ClipStarted(ClipDefinition clip)
        {
            savedFacing = clip.direction;
            if (plannedClip == clip && clip.loopMode != "transition") PoseReady();
            Changed?.Invoke();
        }
        void ClipCompleted(ClipDefinition clip)
        {
            if (plannedClip == clip && clip.loopMode == "transition") PoseReady();
        }
        void PoseReady()
        {
            if (!CanEnter()) { AbandonTrip(); return; }
            plannedClip = null;
            bool resumed = resumingPose;
            string activity = resumingPose ? Routine.current : Routine.pending;
            int finalMask = RoutineEngine.Mask(activity);
            if (activity == "door_wait") finalMask |= Available(Options());
            if (!resumingPose && !RoutineEngine.Enter(Routine, activity, Now, finalMask)) { AbandonTrip(); return; }
            resumingPose = false;
            StartPresentation(activity);
            Changed?.Invoke();
            if (!resumed) ActivityEntered?.Invoke(activity);
        }
        void PlaybackFailed(ClipDefinition failed)
        {
            if (plannedClip == null && travel.Count == 0) return;
            blockedActivity = RoutineEngine.Mask(Routine.pending);
            retryAt = Time.unscaledTime + 10;
            if (resumingPose) RoutineEngine.Interrupt(Routine, Now);
            plannedClip = null; approach = null; resumingPose = false;
            travel.Clear(); manualWalk = false; map.Release(Id); RoutineEngine.ClearPending(Routine);
            nextDecision = Time.unscaledTime + 1;
        }
    }
}
