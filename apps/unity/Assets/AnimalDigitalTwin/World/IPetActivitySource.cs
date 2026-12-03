using System;

namespace AnimalTwin
{
    public readonly struct PetActivity
    {
        public readonly string Action;
        public readonly string Direction;
        public readonly DateTimeOffset ObservedAt;
        public PetActivity(string action, string direction, DateTimeOffset observedAt)
        { Action = action; Direction = direction; ObservedAt = observedAt; }
    }

    // Optional adapter for timestamped observations. The native habitat supplies simulated behaviour by default.
    public interface IPetActivitySource
    {
        bool TryRead(string petId, out PetActivity observation);
    }
}
