using System;
using System.Globalization;
using UnityEngine;

namespace AnimalTwin
{
    public static class HabitatLocalClock
    {
        static DateTimeOffset sampled;
        static double sampledAt = -1, zoneCheck;
        static string caption;
        public static void Invalidate() { sampledAt = -1; zoneCheck = 0; }
        public static DateTimeOffset LocalNow { get { Sample(); return sampled; } }
        public static string Caption { get { Sample(); return caption; } }
        static void Sample()
        {
            double at = Time.realtimeSinceStartupAsDouble;
            if (sampledAt >= 0 && at >= sampledAt && at - sampledAt < .25) return;
            if (at < sampledAt || at >= zoneCheck) { TimeZoneInfo.ClearCachedData(); zoneCheck = at + 60; }
            sampledAt = at;
            var next = DateTimeOffset.Now;
            if (caption == null || next.Hour != sampled.Hour || next.Minute != sampled.Minute)
                caption = "本地时间 " + next.ToString("HH:mm", CultureInfo.InvariantCulture);
            sampled = next;
        }
    }
}
