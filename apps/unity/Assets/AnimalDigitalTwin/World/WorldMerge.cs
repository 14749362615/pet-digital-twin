using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace AnimalTwin
{
    public static class WorldMerge
    {
        static RoutineState CopyRoutine(RoutineState state) => state == null ? null :
            JsonUtility.FromJson<RoutineState>(JsonUtility.ToJson(state));
        static bool SameRoutine(RoutineState a, RoutineState b) => ReferenceEquals(a, b) || (a != null && b != null &&
            JsonUtility.ToJson(a) == JsonUtility.ToJson(b));
        static Placement Copy(Placement p) => new Placement { pet_id = p.pet_id, x = p.x, y = p.y, direction = p.direction,
            routine = CopyRoutine(p.routine) };
        public static WorldState Copy(WorldState state) => new WorldState {
            scene = state.scene, pets = (state.pets ?? Array.Empty<Placement>()).Select(Copy).ToArray()
        };
        public static WorldState Resolve(WorldState original, WorldState local, WorldState remote, HashSet<string> ownedPets)
        {
            var before = original.pets.ToDictionary(p => p.pet_id);
            var edits = local.pets.ToDictionary(p => p.pet_id);
            var merged = remote.pets.Where(p => ownedPets.Contains(p.pet_id)).ToDictionary(p => p.pet_id, Copy);
            foreach (var id in before.Keys) if (!edits.ContainsKey(id)) merged.Remove(id);
            foreach (var edit in edits.Values)
            {
                if (!ownedPets.Contains(edit.pet_id)) continue;
                if (!before.TryGetValue(edit.pet_id, out var initial)) { merged[edit.pet_id] = Copy(edit); continue; }
                bool moved = edit.x != initial.x || edit.y != initial.y;
                bool turned = edit.direction != initial.direction;
                bool progressed = !SameRoutine(edit.routine, initial.routine);
                if (!moved && !turned && !progressed) continue;
                if (!merged.TryGetValue(edit.pet_id, out var result)) merged[edit.pet_id] = Copy(edit);
                else
                {
                    if (moved) { result.x = edit.x; result.y = edit.y; }
                    if (turned) result.direction = edit.direction;
                    if (progressed && (SameRoutine(result.routine, initial.routine) || result.routine == null ||
                        (edit.routine != null && edit.routine.simulatedUtc >= result.routine.simulatedUtc)))
                        result.routine = CopyRoutine(edit.routine);
                }
            }
            return new WorldState { scene = original.scene == local.scene ? remote.scene : local.scene, pets = merged.Values.ToArray() };
        }
    }
}
