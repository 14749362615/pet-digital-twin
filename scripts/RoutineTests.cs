using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Serialization;
using AnimalTwin;

internal static class RoutineTests
{
    // 2025-01-01 00:00 in UTC+08:00. Pure state only, no asset or simulation clock mocking.
    const long Start = 1735660800;
    const int Offset = 480, Day = 86400, Days = 30, Pets = 32;
    static readonly XmlSerializer Serializer = new XmlSerializer(typeof(RoutineState));

    static void Check(bool condition, string message)
    {
        if (!condition)
            throw new InvalidOperationException(message);
    }
    static int M(string id) => RoutineEngine.Mask(id);
    static string Encode(RoutineState s)
    {
        using (var output = new StringWriter(CultureInfo.InvariantCulture))
        {
            Serializer.Serialize(output, s);
            return output.ToString();
        }
    }
    static RoutineState Decode(string xml)
    {
        using (var reader = new StringReader(xml)) return (RoutineState)Serializer.Deserialize(reader);
    }
    static void Until(RoutineState s, long end, int mask, Action<string, long, long> visit = null, int events = 2048)
    {
        while (!RoutineEngine.Advance(s, end, mask, visit, events))
        {
        }
        Check(s.simulatedUtc == end && RoutineEngine.IsValid(s, s.species, end), "Invalid simulated cursor or state");
    }
    static RoutineState New(string species = "cat", string id = "test",
                            long time = Start) => RoutineEngine.Create(species, id, time, Offset);
    static void DeferredEntry()
    {
        var s = New();
        string picked = RoutineEngine.Choose(s, Start, M("eat"));
        Check(picked == "eat" && s.current == "" && s.endsUtc == 0, "Choosing started the dwell early");
        long selectedSeed = s.rng;
        s.targetId = "bowl";
        Check(RoutineEngine.Choose(s, Start + 80, M("eat")) == "eat" && s.rng == selectedSeed &&
                  s.targetId == "bowl" && s.seconds[3] == 0 && s.todayTransitionSeconds == 80,
              "A travelling candidate was rerolled");
        Check(!RoutineEngine.Enter(s, "eat", Start + 90, 0), "Entered a now-occupied spot");
        RoutineEngine.ClearPending(s);
        Check(s.pending == "" && s.targetId == "" && s.rng == selectedSeed, "Cancellation consumed the dwell sample");
        RoutineEngine.Choose(s, Start + 90, M("eat"));
        Check(RoutineEngine.Enter(s, "eat", Start + 92, M("eat")) && s.startedUtc == Start + 92, "Arrival failed");
        long seed = s.rng, deadline = s.endsUtc;
        Check(RoutineEngine.Enter(s, "eat", Start + 93, M("eat")) && s.endsUtc == deadline && s.rng == seed,
              "Duplicate entry rerolled duration");
        Until(s, deadline, M("groom"));
        Check(s.seconds[3] == deadline - (Start + 92) && s.lastMealUtc == Start + 92, "Meal duration accounting");
        Check(RoutineEngine.Choose(s, deadline, M("groom")) == "groom", "Reachable grooming not selected");
        RoutineEngine.Enter(s, "groom", deadline, M("groom"));
        long groomEnd = s.endsUtc;
        Until(s, groomEnd, M("watch"));
        Check(RoutineEngine.Choose(s, groomEnd, M("watch")) == "watch", "Reachable watch not selected");
    }
    static void MidnightAndRestore()
    {
        var s = New("dog", "midnight", Start + Day - 60);
        long previousDay = s.day;
        RoutineEngine.Choose(s, s.simulatedUtc, M("sleep"));
        RoutineEngine.Enter(s, "sleep", s.simulatedUtc, M("sleep"));
        long seed = s.rng;
        RoutineEngine.Accrue(s, Start + Day + 50);
        Check(s.seconds[0] == 50 && s.awakeSeconds == 0 && s.rng == seed && s.day == previousDay + 1,
              "Cross-midnight reset");
        long t = s.simulatedUtc;
        RoutineEngine.Accrue(s, t - 20);
        Check(t == s.simulatedUtc && s.seconds[0] == 50, "Clock rollback double counted");
        Check(!RoutineEngine.IsValid(s, "dog", t - 1), "Accepted future save");
        var damaged = Decode(Encode(s));
        damaged.endsUtc = damaged.startedUtc;
        Check(!RoutineEngine.IsValid(damaged, "dog", t), "Accepted empty active lifetime");
        bool rejected = false;
        try
        {
            RoutineEngine.Advance(damaged, t + 86400, RoutineEngine.AllMask);
        }
        catch (ArgumentException)
        {
            rejected = true;
        }
        Check(rejected, "Invalid save entered replay loop");
        var a = New("dog", "resume", Start + 12345);
        var b = Decode(Encode(a));
        long end = a.simulatedUtc + Day * Days;
        Until(a, end, RoutineEngine.AllMask);
        for (long stop = b.simulatedUtc + 3743; stop < end; stop += 3743)
            Until(b, stop, RoutineEngine.AllMask, null, 2);
        b = Decode(Encode(b));
        Until(b, end, RoutineEngine.AllMask, null, 2);
        Check(Encode(a) == Encode(b), "Resume/chunk size changed the deterministic state");
    }
    static void SpeciesAndAvailability()
    {
        var cat = New();
        Until(cat, Start + 2 * Day, M("outing") | M("door_wait") | M("return_home"));
        Check(cat.seconds.Sum() == 0 && cat.current == "" && cat.pending == "", "Cat went on dog outing");
        var dog = New("dog");
        Check(RoutineEngine.Choose(dog, Start, M("scratch") | M("litter") | M("door_wait")) == null,
              "Chose impossible species or doorway");
        int exit = M("door_wait") | M("outing") | M("return_home");
        var reserved = New("dog", "reserved");
        RoutineEngine.Choose(reserved, Start, exit);
        Check(!RoutineEngine.Enter(reserved, "door_wait", Start, M("door_wait")) &&
                  RoutineEngine.Choose(reserved, Start, M("door_wait")) == null,
              "Did not recheck doorway availability");
        foreach (string id in new[] { "door_wait", "outing", "return_home" })
        {
            int mask = (id == "door_wait" ? exit : RoutineEngine.AllMask);
            if (id == "return_home")
                Check(RoutineEngine.Choose(dog, dog.simulatedUtc, M("rest")) == null,
                      "Started an indoor goal outside");
            Check(RoutineEngine.Choose(dog, dog.simulatedUtc, mask) == id, "Broken outing chain " + id);
            RoutineEngine.Enter(dog, id, dog.simulatedUtc, mask);
            Until(dog, dog.endsUtc, mask);
        }
        Check(dog.recent[0] == "return_home", "Return failed to record arrival");
        int maskOnlyRest = M("rest");
        var copy = New("dog", "bound");
        Check(!RoutineEngine.Advance(copy, Start + 30 * Day, maskOnlyRest, null, 1), "Lost bounded replay");
        Until(copy, Start + 30 * Day, maskOnlyRest);
        var blocked = New();
        Until(blocked, Start + 150 * Day, 0);
        Check(blocked.current == "" && blocked.pending == "", "All-occupied location created activity");
        var oneClip = New("cat", "limited");
        Until(oneClip, Start + Days * Day, M("watch"),
              (id, a, b) => Check(id == "watch", "Entered an unavailable action"));
    }
    static void OffsetChanges()
    {
        var s = New();
        long utc = Start + 2 * 3600;
        Until(s, utc, M("watch"));
        RoutineEngine.Interrupt(s, utc);
        RoutineEngine.Choose(s, utc, M("sleep"));
        RoutineEngine.Enter(s, "sleep", utc, M("sleep"));
        s.targetId = "bed";
        long rng = s.rng, end = s.endsUtc, meal = s.lastMealUtc;
        RoutineEngine.RebaseOffset(s, utc + 100, 540);
        Check(s.seconds[2] == 7200 && s.seconds[0] == 100 && s.offsetMinutes == 540, "Forward clock lost history");
        RoutineEngine.RebaseOffset(s, utc + 100, 420);
        Check(s.seconds[2] == 0 && s.seconds[0] == 100 && s.todayTransitionSeconds == 0 && s.offsetMinutes == 420 &&
                  s.endsUtc == end && s.rng == rng && s.lastMealUtc == meal && s.targetId == "bed" &&
                  RoutineEngine.IsValid(s, "cat", utc + 100),
              "Shrinking local day misattributed dwell or reset biology");
        string before = Encode(s);
        RoutineEngine.RebaseOffset(s, utc + 90, 0);
        Check(Encode(s) == before, "Time rollback rewrote local day");
        var pending = New("cat", "zone", Start + Day - 1800);
        RoutineEngine.Choose(pending, pending.simulatedUtc, M("eat"));
        pending.targetId = "bowl";
        long oldDay = pending.day;
        rng = pending.rng;
        RoutineEngine.RebaseOffset(pending, pending.simulatedUtc + 11, 600);
        Check(pending.day == oldDay + 1 && pending.pending == "eat" && pending.targetId == "bowl" &&
                  pending.rng == rng && RoutineEngine.IsValid(pending, "cat", pending.simulatedUtc),
              "Date-line crossing broke a travelling goal");
        var clone = Decode(Encode(s));
        Until(s, utc + 2 * Day, RoutineEngine.AllMask);
        Until(clone, utc + 2 * Day, RoutineEngine.AllMask, null, 1);
        Check(Encode(s) == Encode(clone), "Rebased state lost determinism after restore");
    }
    static void ContextBranch(string species, string last, string previous, string favorite)
    {
        var alternatives = new HashSet<string>();
        int follows = 0;
        for (int i = 0; i < 1000; i++)
        {
            var s = New(species, "branch-" + i, Start + 10 * 3600);
            s.awakeSeconds = 3600;
            s.exertion = 500;
            s.lastMealUtc = s.simulatedUtc - 5400;
            s.lastDrinkUtc = s.simulatedUtc - 2700;
            s.recent[0] = last;
            s.recent[1] = previous;
            string next = RoutineEngine.Choose(s, s.simulatedUtc, RoutineEngine.AllMask);
            if (next == favorite)
                follows++;
            else
                alternatives.Add(next);
        }
        Console.WriteLine(species + " after " + last + ": " + favorite + " " + follows + "/1000, " +
                          alternatives.Count + " different alternatives");
        Check(follows > 680 && follows < 950 && alternatives.Count >= 3, "Context is deterministic or lacks bias");
        var unavailable = New(species);
        unavailable.recent[0] = last;
        unavailable.recent[1] = previous;
        Check(RoutineEngine.Choose(unavailable, Start, M("play")) == "play", "Unreachable contextual preference");
    }
    static void DemoChain(string species, params string[] ids)
    {
        var s = New(species);
        s.rng = 17239213;
        s.pending = ids[0];
        foreach (string expected in ids)
        {
            Check(RoutineEngine.Choose(s, s.simulatedUtc, RoutineEngine.AllMask) == expected,
                  "Demo seed: " + expected);
            Check(RoutineEngine.Enter(s, expected, s.simulatedUtc, RoutineEngine.AllMask), "Demo arrival");
            Until(s, s.endsUtc, RoutineEngine.AllMask);
        }
    }
    // The scene supplies identical wall-clock path arrivals and clip-start events.
    // Render ticks can only poll a candidate, checkpoint the clock, or present the
    // currently running dwell. Real actor pathfinding is exercised by the player tests.
    static RoutineState RunRenderLoop(int fps, List<string> events)
    {
        const int spanSeconds = 40 * 60;
        var s = New("cat", "fixed-frame-comparison");
        int available = M("eat") | M("groom") | M("drink") | M("explore") | M("play") | M("scratch");
        long checkpoint = Start, nextDecisionSecond = Start, arriveAt = 0;
        int trip = 0;
        for (int tick = 0; tick <= spanSeconds * fps; tick++)
        {
            long now = Start + tick / fps;
            if (now >= checkpoint + 60)
            {
                RoutineEngine.Accrue(s, now);
                checkpoint = now;
            }
            if (!string.IsNullOrEmpty(s.current) && now < s.endsUtc)
                continue;
            if (now < nextDecisionSecond)
                continue;
            bool travelling = !string.IsNullOrEmpty(s.pending);
            string choice = RoutineEngine.Choose(s, now, available);
            Check(choice != null, "Lost all reachable candidates during frame polling");
            if (!travelling)
            {
                s.targetId = "spot-" + choice;
                arriveAt = now + 3 + ++trip % 7;
                events.Add("choose " + now + " " + choice + " " + s.rng);
            }
            if (now < arriveAt)
                continue;
            Check(RoutineEngine.Enter(s, choice, now, available), "Could not enter after path and pose were ready");
            events.Add("enter " + s.startedUtc + " " + s.endsUtc + " " + s.current + " " + s.rng);
            nextDecisionSecond = s.endsUtc;
        }
        RoutineEngine.Accrue(s, Start + spanSeconds);
        Check(events.Count >= 10 && RoutineEngine.IsValid(s, "cat", Start + spanSeconds),
              "Insufficient transitions or corrupt final render-loop state");
        return s;
    }
    static void FrameRateEquivalence()
    {
        var slow = new List<string>();
        var fast = new List<string>();
        var at30 = RunRenderLoop(30, slow);
        var at120 = RunRenderLoop(120, fast);
        Check(slow.SequenceEqual(fast), "Render rate changed a choice, RNG draw, arrival or sampled duration");
        Check(Encode(at30) == Encode(at120), "Render rate changed serialized routine state");
        Console.WriteLine("30/120 FPS: identical " + slow.Count +
                          " selection/arrival events and final save over 40 min");
    }
    static void NeedsChangeSelection()
    {
        int restedSleep = 0, tiredSleep = 0, hydratedDrink = 0, thirstyDrink = 0, restAfterExercise = 0,
            restAtBaseline = 0, recentlyFed = 0, hungry = 0, firstWatch = 0, repeatedWatch = 0;
        for (int i = 0; i < 1000; i++)
        {
            string id = "context-" + i;
            RoutineState rested = New("dog", id), tired = New("dog", id);
            rested.awakeSeconds = 0;
            tired.awakeSeconds = 8 * 3600;
            int options = M("sleep") | M("watch");
            if (RoutineEngine.Choose(rested, Start, options) == "sleep")
                restedSleep++;
            if (RoutineEngine.Choose(tired, Start, options) == "sleep")
                tiredSleep++;
            RoutineState replete = New("dog", id), active = New("dog", id);
            replete.lastDrinkUtc = Start;
            active.lastDrinkUtc = Start - 4 * 3600;
            active.exertion = 3600;
            options = M("drink") | M("watch");
            if (RoutineEngine.Choose(replete, Start, options) == "drink")
                hydratedDrink++;
            if (RoutineEngine.Choose(active, Start, options) == "drink")
                thirstyDrink++;
            RoutineState mild = New("dog", id), hard = New("dog", id);
            hard.exertion = 3600;
            options = M("rest") | M("explore");
            if (RoutineEngine.Choose(mild, Start, options) == "rest")
                restAtBaseline++;
            if (RoutineEngine.Choose(hard, Start, options) == "rest")
                restAfterExercise++;
            RoutineState justAte = New("cat", id), emptyBowl = New("cat", id);
            justAte.lastMealUtc = Start;
            emptyBowl.lastMealUtc = Start - 5 * 3600;
            options = M("eat") | M("explore");
            if (RoutineEngine.Choose(justAte, Start, options) == "eat")
                recentlyFed++;
            if (RoutineEngine.Choose(emptyBowl, Start, options) == "eat")
                hungry++;
            RoutineState fresh = New("cat", id), repeated = New("cat", id);
            repeated.recent[0] = "watch";
            options = M("rest") | M("watch");
            if (RoutineEngine.Choose(fresh, Start, options) == "watch")
                firstWatch++;
            if (RoutineEngine.Choose(repeated, Start, options) == "watch")
                repeatedWatch++;
        }
        Check(tiredSleep > restedSleep + 70 && thirstyDrink > hydratedDrink + 150 &&
                  restAfterExercise > restAtBaseline + 40 && hungry > recentlyFed + 150 &&
                  firstWatch > repeatedWatch + 75,
              "Recent history did not affect choices");
    }
    sealed class Totals
    {
        public readonly long[] seconds = new long[RoutineEngine.Ids.Length];
        public long nightSleep, daySleep, nightSeconds, daySeconds;
        public void Visit(string id, long start, long end)
        {
            int index = Array.IndexOf(RoutineEngine.Ids, id);
            Check(index >= 0, "Unexpected wait in all-available benchmark");
            seconds[index] += end - start;
            long cursor = start;
            while (cursor < end)
            {
                long next = Math.Min(end, cursor - cursor % 3600 + 3600);
                int hour = (int)((cursor + Offset * 60) % Day / 3600);
                if (hour >= 22 || hour < 6)
                {
                    nightSeconds += next - cursor;
                    if (id == "sleep")
                        nightSleep += next - cursor;
                }
                else
                {
                    daySeconds += next - cursor;
                    if (id == "sleep")
                        daySleep += next - cursor;
                }
                cursor = next;
            }
        }
    }
    static void Measure(string species)
    {
        var totals = new Totals();
        double minQuiet = 1440, maxQuiet = 0;
        for (int n = 0; n < Pets; n++)
        {
            var s = New(species, "cohort-" + n);
            long quiet = 0;
            Until(s, Start + Days * Day, RoutineEngine.AllMask,
                  (id, a, b) =>
                  {
                      totals.Visit(id, a, b);
                      if (id == "sleep" || id == "rest" || (species == "dog" && id == "watch"))
                          quiet += b - a;
                  });
            double petQuiet = quiet / (60.0 * Days);
            minQuiet = Math.Min(minQuiet, petQuiet);
            maxQuiet = Math.Max(maxQuiet, petQuiet);
        }
        Check(totals.seconds.Sum() == (long)Pets * Days * Day, "30-day time budget lost time");
        double[] minutes = totals.seconds.Select(v => v / (60.0 * Days * Pets)).ToArray();
        Console.WriteLine(species + " (" + Pets + " independent seeds × " + Days + " days), mean min/day");
        for (int i = 0; i < minutes.Length; i++)
            Console.Write(RoutineEngine.Ids[i] + "=" + minutes[i].ToString("F1") + " ");
        Console.WriteLine();
        double night = 100.0 * totals.nightSleep / totals.nightSeconds,
               day = 100.0 * totals.daySleep / totals.daySeconds;
        Console.WriteLine("Sleeping fraction 22:00–06:00=" + night.ToString("F1") +
                          "%, 06:00–22:00=" + day.ToString("F1") + "%");
        double quietMean = minutes[0] + minutes[1] + (species == "dog" ? minutes[2] : 0);
        Console.WriteLine("Quiet min/day mean=" + quietMean.ToString("F1") + "; range of individual 30-day means=" +
                          minQuiet.ToString("F1") + "–" + maxQuiet.ToString("F1"));
        if (species == "cat")
        {
            Check(Math.Abs(quietMean - 900) < 30 && Math.Abs(minutes[6] - 78) < 7 && Math.Abs(minutes[3] - 68) < 7 &&
                      Math.Abs(minutes[5] - 30) < 5,
                  "Cat budget deviates from the configured study-based targets");
        }
        else
        {
            Check(Math.Abs(quietMean - 1254) < 30 && Math.Abs(minutes[0] - 648) < 25 && minutes[11] > 25 &&
                      minutes[11] < 90,
                  "Dog budget deviates from the configured study-based targets");
        }
        Check(night > day + 8, "Missing nighttime preference");
    }
    static void Main()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        DeferredEntry();
        MidnightAndRestore();
        OffsetChanges();
        FrameRateEquivalence();
        SpeciesAndAvailability();
        NeedsChangeSelection();
        ContextBranch("cat", "eat", "", "groom");
        ContextBranch("cat", "groom", "eat", "watch");
        ContextBranch("dog", "return_home", "outing", "drink");
        ContextBranch("dog", "drink", "return_home", "rest");
        DemoChain("cat", "eat", "groom", "watch");
        DemoChain("dog", "door_wait", "outing", "return_home", "drink", "rest");
        Measure("cat");
        Measure("dog");
        Console.WriteLine("Routine checks passed.");
    }
}
