using System;
using System.Collections.Generic;

namespace AnimalTwin.Editor
{
    public static class WorldRoutineMergeTests
    {
        public static void Run()
        {
            const long start = 1800000000;
            var original = new WorldState { scene = "home", pets = new[] { new Placement {
                pet_id = "cat", direction = "right", routine = RoutineEngine.Create("cat", "cat", start, 480)
            }}};
            var local = WorldMerge.Copy(original);
            var remote = WorldMerge.Copy(original);
            var owned = new HashSet<string> { "cat" };
            local.pets[0].x = 1.5f;
            var serverRoutine = remote.pets[0].routine;
            var mask = RoutineEngine.Mask("sleep");
            RoutineEngine.Choose(serverRoutine, start + 5, mask);
            if (!RoutineEngine.Enter(serverRoutine, "sleep", start + 6, mask)) throw new Exception("Cannot prepare sleeping snapshot.");
            RoutineEngine.Accrue(serverRoutine, start + 15);
            if (original.pets[0].routine.seconds[0] != 0 || local.pets[0].routine.current != "")
                throw new Exception("World snapshot aliases a routine or its arrays.");
            var result = WorldMerge.Resolve(original, local, remote, owned).pets[0];
            if (result.x != 1.5f || result.routine.current != "sleep" || result.routine.endsUtc != serverRoutine.endsUtc ||
                result.routine.rng != serverRoutine.rng || result.routine.seconds[0] != 9)
                throw new Exception("A position-only edit must preserve remote routine progress.");
            RoutineEngine.Accrue(result.routine, start + 20);
            if (serverRoutine.seconds[0] != 9) throw new Exception("Merged snapshot aliases remote counters.");
            local.pets[0].routine = result.routine;
            var newer = WorldMerge.Resolve(original, local, remote, owned).pets[0].routine;
            if (newer.simulatedUtc != start + 20 || newer.seconds[0] != 14)
                throw new Exception("A newer local routine must survive conflicting older remote progress.");
        }
    }
}
