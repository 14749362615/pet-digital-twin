using System;

namespace AnimalTwin
{
    // All timestamps are Unix seconds. Each array uses RoutineEngine.Ids order.
    [Serializable]
    public sealed class RoutineState
    {
        public int version, offsetMinutes;
        public string species, current, pending, targetId;
        public long rng, startedUtc, endsUtc, simulatedUtc, day;
        public long awakeSeconds, lastMealUtc, lastDrinkUtc, todayTransitionSeconds;
        public double exertion;
        public long[] seconds, lastEndedUtc;
        public string[] recent;
    }
}
