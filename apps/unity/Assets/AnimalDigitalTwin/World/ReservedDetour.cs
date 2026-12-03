using System;
using System.Collections.Generic;
using UnityEngine;

namespace AnimalTwin
{
    public enum DetourResult { Wait, Replanned, Abandon }

    public sealed class ReservedDetour
    {
        float deadline, nextAttempt;
        int attempts;

        public void NewJourney() { deadline = 0; attempts = 0; }
        public void PassedCell() { deadline = 0; }

        public DetourResult Blocked(float now, string petId, RoutineState routine, Habitat habitat,
            Func<Vector2, Queue<Vector2>> routeTo, out Queue<Vector2> path)
        {
            path = null;
            if (string.IsNullOrEmpty(routine?.pending) || !habitat.HasReservation(petId, routine.targetId))
                return DetourResult.Abandon;
            if (deadline == 0)
            {
                if (attempts >= 3) return DetourResult.Abandon;
                deadline = now + 4;
                nextAttempt = now + .4f;
            }
            if (now >= deadline) return DetourResult.Abandon;
            if (now < nextAttempt) return DetourResult.Wait;
            if (attempts >= 3) return DetourResult.Abandon;
            attempts++;
            nextAttempt = now + 1;
            path = routeTo(habitat.FindPoint(routine.targetId).Position);
            return path.Count > 0 ? DetourResult.Replanned : DetourResult.Wait;
        }
    }
}
