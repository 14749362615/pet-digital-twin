using System;
using static AnimalTwin.RoutineCatalog;

namespace AnimalTwin
{
    public static class RoutineEngine
    {
        public const int AllMask = (1 << Count) - 1;
        public static readonly string[] Ids = Array.ConvertAll(Cat, item => item.Id);
        const long DayLength = 86400, MaxUtc = 253402300799L;
        const int BatchLimit = 2048, HistorySize = 4;
        const double Tau = 2 * Math.PI;

        public static int Mask(string id)
        {
            int index = Array.IndexOf(Ids, id);
            return index < 0 ? 0 : 1 << index;
        }
        public static string Label(string id)
        {
            int index = Array.IndexOf(Ids, id);
            return index < 0 ? "等待" : Cat[index].Label;
        }
        static bool ValidUtc(long utc) => utc >= 0 && utc <= MaxUtc;
        static long LocalDay(long utc, int offset) => (long)Math.Floor((utc + offset * 60L) / (double)DayLength);
        static double Hour(RoutineState s, long utc)
        {
            long shifted = utc + s.offsetMinutes * 60L;
            return (shifted - LocalDay(utc, s.offsetMinutes) * DayLength) / 3600.0;
        }
        static double Unit(RoutineState s)
        {
            uint x = (uint)s.rng;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            s.rng = x;
            return (x + .5) / 4294967296.0;
        }
        public static RoutineState Create(string species, string petId, long utc, int offsetMinutes)
        {
            if (species != "cat" && species != "dog")
                throw new ArgumentException("目前仅支持猫和狗。");
            if (string.IsNullOrEmpty(petId) || !ValidUtc(utc) || offsetMinutes < -840 || offsetMinutes > 840)
                throw new ArgumentException("无效的宠物标识、时间或时区。");
            uint seed = 2166136261;
            foreach (char ch in species + "/" + petId)
                seed = unchecked((seed ^ ch) * 16777619);
            var s = new RoutineState { version = 1,
                                       species = species,
                                       rng = seed == 0 ? 1 : (long)seed,
                                       offsetMinutes = offsetMinutes,
                                       current = "",
                                       pending = "",
                                       targetId = "",
                                       simulatedUtc = utc,
                                       day = LocalDay(utc, offsetMinutes),
                                       seconds = new long[Count],
                                       lastEndedUtc = new long[Count],
                                       recent = new string[HistorySize],
                                       lastMealUtc = utc,
                                       lastDrinkUtc = utc };
            for (int i = 0; i < s.recent.Length; i++)
                s.recent[i] = "";
            // On first observation the pet's exact earlier history is unknown.
            // Spread initial biological phases across individuals without global RNG.
            s.lastMealUtc = Math.Max(0, utc - (long)(Unit(s) * (species == "cat" ? 10800 : 21600)));
            s.lastDrinkUtc = Math.Max(0, utc - (long)(Unit(s) * 7200));
            s.awakeSeconds = (long)(Unit(s) * 5400);
            return s;
        }

        public static bool IsValid(RoutineState s, string species) => IsValid(s, species, MaxUtc);
        public static bool IsValid(RoutineState s, string species, long nowUtc)
        {
            if (s == null || s.version != 1 || s.species != species || (species != "dog" && species != "cat") ||
                !ValidUtc(nowUtc) || !ValidUtc(s.simulatedUtc) || s.simulatedUtc > nowUtc || s.offsetMinutes < -840 ||
                s.offsetMinutes > 840 || s.day != LocalDay(s.simulatedUtc, s.offsetMinutes) || s.rng < 1 ||
                s.rng > uint.MaxValue || s.seconds?.Length != Count || s.lastEndedUtc?.Length != Count ||
                s.recent?.Length != HistorySize || s.todayTransitionSeconds < 0 ||
                s.todayTransitionSeconds > DayLength || s.awakeSeconds < 0 || s.awakeSeconds > MaxUtc + 5400 ||
                !(s.exertion >= 0 && s.exertion <= 3600) || s.lastMealUtc < 0 || s.lastMealUtc > s.simulatedUtc ||
                s.lastDrinkUtc < 0 || s.lastDrinkUtc > s.simulatedUtc)
                return false;
            long total = s.todayTransitionSeconds;
            var catalog = For(species);
            for (int i = 0; i < Count; i++)
            {
                if (s.seconds[i] < 0 || s.seconds[i] > DayLength || s.lastEndedUtc[i] < 0 ||
                    s.lastEndedUtc[i] > s.simulatedUtc)
                    return false;
                total += s.seconds[i];
            }
            if (total > DayLength)
                return false;
            foreach (string entry in s.recent)
                if (!AllowedId(entry, catalog))
                    return false;
            if (!AllowedId(s.current, catalog) || !AllowedId(s.pending, catalog))
                return false;
            if (string.IsNullOrEmpty(s.current))
                return s.startedUtc == 0 && s.endsUtc == 0;
            return string.IsNullOrEmpty(s.pending) && ValidUtc(s.startedUtc) && ValidUtc(s.endsUtc) &&
                   s.startedUtc <= s.simulatedUtc && s.endsUtc > s.simulatedUtc &&
                   s.endsUtc - s.startedUtc <= 6 * 3600;
        }

        static bool AllowedId(string id, RoutineSpec[] catalog)
        {
            if (string.IsNullOrEmpty(id))
                return true;
            int i = Array.IndexOf(Ids, id);
            return i >= 0 && catalog[i].Minutes > 0;
        }
        static void CheckTime(RoutineState s, long utc)
        {
            if (s == null || !ValidUtc(utc))
                throw new ArgumentException("作息时间无效。");
        }

        static void Finish(RoutineState s, long utc)
        {
            int index = Array.IndexOf(Ids, s.current);
            if (index >= 0 && utc > s.startedUtc)
            {
                Array.Copy(s.recent, 0, s.recent, 1, HistorySize - 1);
                s.recent[0] = s.current;
                s.lastEndedUtc[index] = utc;
            }
            s.current = "";
            s.startedUtc = 0;
            s.endsUtc = 0;
            s.targetId = "";
        }
        static int ExertionRate(int i)
        {
            if (i == Play)
                return 3;
            if (i == Explore || i == Out)
                return 2;
            if (i == Sleep || i == Rest || i == Drink)
                return -2;
            return -1;
        }
        static void Record(RoutineState s, long end, int activity, Action<string, long, long> interval)
        {
            long start = s.simulatedUtc;
            if (end <= start)
                return;
            long elapsed = end - start;
            long day = LocalDay(end, s.offsetMinutes);
            long sameDay = elapsed;
            if (s.day != day)
            {
                Array.Clear(s.seconds, 0, Count);
                s.todayTransitionSeconds = 0;
                s.day = day;
                sameDay = end - (day * DayLength - s.offsetMinutes * 60L);
            }
            if (activity < 0)
                s.todayTransitionSeconds += sameDay;
            else
                s.seconds[activity] += sameDay;
            if (activity == Sleep)
                s.awakeSeconds = 0;
            else
                s.awakeSeconds += elapsed;
            s.exertion = Math.Max(0, Math.Min(3600, s.exertion + elapsed * ExertionRate(activity)));
            s.simulatedUtc = end;
            interval?.Invoke(activity >= 0 ? Ids[activity] : "", start, end);
        }

        // Advance the clock online without making a decision. Waiting/travel after
        // an elapsed dwell is accounted separately until the actor actually arrives.
        public static void Accrue(RoutineState s, long utc) => Accrue(s, utc, null);
        // Switch home-clock interpretation at the observed UTC instant. A day
        // whose new midnight is earlier can retain all already-observed seconds.
        // If midnight shifted forward, rebuild only the known current dwell
        // after the new boundary. Older aggregate counts cannot safely be split.
        public static void RebaseOffset(RoutineState s, long utc, int offsetMinutes)
        {
            CheckTime(s, utc);
            if (offsetMinutes < -840 || offsetMinutes > 840)
                throw new ArgumentException("时区偏移超出范围。");
            if (utc < s.simulatedUtc)
                return;
            Accrue(s, utc);
            if (s.offsetMinutes == offsetMinutes)
                return;
            long oldMidnight = s.day * DayLength - s.offsetMinutes * 60L;
            long newDay = LocalDay(utc, offsetMinutes);
            long newMidnight = newDay * DayLength - offsetMinutes * 60L;
            if (newMidnight > oldMidnight)
            {
                Array.Clear(s.seconds, 0, Count);
                s.todayTransitionSeconds = 0;
                int current = Array.IndexOf(Ids, s.current);
                if (current >= 0)
                    s.seconds[current] = utc - Math.Max(newMidnight, s.startedUtc);
            }
            s.day = newDay;
            s.offsetMinutes = offsetMinutes;
        }

        static void Accrue(RoutineState s, long utc, Action<string, long, long> interval)
        {
            CheckTime(s, utc);
            if (utc < s.simulatedUtc)
                return;
            if (!string.IsNullOrEmpty(s.current))
            {
                int index = Array.IndexOf(Ids, s.current);
                Record(s, Math.Min(s.endsUtc, utc), index, interval);
                if (utc >= s.endsUtc)
                    Finish(s, s.endsUtc);
            }
            Record(s, utc, -1, interval);
        }

        public static void ClearPending(RoutineState s)
        {
            if (string.IsNullOrEmpty(s.pending))
                return;
            s.pending = "";
            s.targetId = "";
        }
        public static void Interrupt(RoutineState s, long utc)
        {
            Accrue(s, utc);
            if (utc < s.simulatedUtc)
                return;
            if (!string.IsNullOrEmpty(s.current))
                Finish(s, s.simulatedUtc);
            ClearPending(s);
        }

        static bool Has(int mask, int index) => (mask & (1 << index)) != 0;
        static bool CanEnter(int mask, int index) => index >= 0 && Has(mask, index) &&
                                                     (index != Door || (Has(mask, Out) && Has(mask, Home)));
        // Location changes are causal. In particular an outside dog must return
        // before it can choose an indoor activity, even if the doorway is blocked.
        static int RequiredFollowup(RoutineState s)
        {
            if (s.species == "dog" && s.recent[0] == Ids[Door])
                return Out;
            if (s.species == "dog" && s.recent[0] == Ids[Out])
                return Home;
            return -1;
        }

        // These probabilities are simulation parameters. On the other draws
        // every available goal competes using the usual needs and circadian weights.
        static int PreferredFollowup(RoutineState s, int mask)
        {
            string last = s.recent[0];
            int next;
            double chance;
            if (s.species == "dog")
            {
                if (last == Ids[Home])
                {
                    next = Drink;
                    chance = .84;
                }
                else if (last == Ids[Drink] && s.recent[1] == Ids[Home])
                {
                    next = Rest;
                    chance = .78;
                }
                else
                    return -1;
            }
            else if (last == Ids[Eat])
            {
                next = Groom;
                chance = .82;
            }
            else if (last == Ids[Groom] && s.recent[1] == Ids[Eat])
            {
                next = Watch;
                chance = .76;
            }
            else
                return -1;
            return Has(mask, next) && Unit(s) < chance ? next : -1;
        }
        static double Clamp(double value, double low, double high) => Math.Max(low, Math.Min(high, value));
        static double Peak(double hour, double center, double width)
        {
            double d = Math.Abs(hour - center);
            d = Math.Min(d, 24 - d);
            return Math.Exp(-d * d / (2 * width * width));
        }
        static double Daylight(double hour) => .5 + .5 * Math.Cos((hour - 14) * Tau / 24);

        static double Weight(RoutineState s, RoutineSpec spec, int i, double daylight, double peaks)
        {
            double need = 1, rhythm = 1;
            bool cat = s.species == "cat";
            double awake = s.awakeSeconds / 3600.0, load = s.exertion / 3600.0;
            switch (i)
            {
            case Sleep:
                need = Clamp(.70 + .25 * awake, .70, 2.3);
                rhythm = (cat ? 1.55 : 2.15) - daylight * (cat ? .90 : 1.85);
                break;
            case Rest:
                need = 1 + .55 * load;
                rhythm = 1.18 - .30 * peaks;
                break;
            case Watch:
                rhythm = .83 + .36 * daylight;
                break;
            case Eat:
                double mealHours = (s.simulatedUtc - s.lastMealUtc) / 3600.0;
                need = Clamp(mealHours / (cat ? 2.1 : 6.0), .03, 2.6);
                rhythm = (cat ? .72 : .38) + .85 * peaks;
                break;
            case Drink:
                double drinkHours = (s.simulatedUtc - s.lastDrinkUtc) / 3600.0;
                need = Clamp(drinkHours / 2.0 + .95 * load, .04, 2.8);
                rhythm = .7 + .5 * daylight;
                break;
            case Explore:
            case Play:
            case Door:
                rhythm = (cat ? .50 : .18) + .48 * daylight + (cat ? 1.25 : 1.75) * peaks;
                need = 1 - .35 * load;
                break;
            case Litter:
                long last = s.lastEndedUtc[Litter];
                need = last == 0 ? .8 : Clamp((s.simulatedUtc - last) / 10800.0, .02, 2.0);
                break;
            default:
                rhythm = .75 + .4 * daylight;
                break;
            }
            double repeats = s.recent[0] == spec.Id ? .38 : s.recent[1] == spec.Id ? .78 : 1;
            // Outing frequency drives the whole doorway sequence, not three
            // independent chances to leave/return from the same outing.
            double starts = i == Door ? Dog[Out].Minutes / Dog[Out].Mean : spec.Minutes / spec.Mean;
            return starts * need * rhythm * repeats;
        }

        public static string Choose(RoutineState s, long utc, int availableMask)
        {
            Accrue(s, utc);
            if (utc < s.simulatedUtc || !string.IsNullOrEmpty(s.current))
                return null;
            if (!string.IsNullOrEmpty(s.pending))
            {
                if (CanEnter(availableMask, Array.IndexOf(Ids, s.pending)))
                    return s.pending;
                ClearPending(s);
            }
            int next = RequiredFollowup(s);
            if (next >= 0 && !CanEnter(availableMask, next))
                return null;
            if (next < 0)
                next = PreferredFollowup(s, availableMask);
            if (next < 0)
            {
                var catalog = For(s.species);
                var weights = new double[Count];
                double hour = Hour(s, utc), daylight = Daylight(hour);
                double peaks = Peak(hour, 7, 2) + Peak(hour, 19, 2.3);
                double sum = 0;
                for (int i = 0; i < Count; i++)
                {
                    if (!CanEnter(availableMask, i) || catalog[i].Minutes <= 0 || i == Out || i == Home)
                        continue;
                    weights[i] = Weight(s, catalog[i], i, daylight, peaks);
                    sum += weights[i];
                }
                if (sum <= 0)
                    return null;
                double ticket = Unit(s) * sum;
                for (int i = 0; i < Count; i++)
                {
                    if (weights[i] <= 0)
                        continue;
                    next = i;
                    ticket -= weights[i];
                    if (ticket < 0)
                        break;
                }
            }
            s.pending = Ids[next];
            s.targetId = "";
            return s.pending;
        }

        public static bool Enter(RoutineState s, string activity, long utc, int availableMask)
        {
            Accrue(s, utc);
            if (utc < s.simulatedUtc || utc == MaxUtc || string.IsNullOrEmpty(activity))
                return false;
            if (s.current == activity)
                return true;
            int i = Array.IndexOf(Ids, activity);
            if (!CanEnter(availableMask, i) || s.pending != activity || !string.IsNullOrEmpty(s.current))
                return false;
            var spec = For(s.species)[i];
            double roll = Unit(s), span = spec.Long - spec.Short;
            double cut = (spec.Typical - spec.Short) / span;
            double minutes = roll < cut ? spec.Short + Math.Sqrt(roll * span * (spec.Typical - spec.Short))
                                        : spec.Long - Math.Sqrt((1 - roll) * span * (spec.Long - spec.Typical));
            if (i == Sleep)
                minutes *= 1.2 - .43 * Daylight(Hour(s, utc));
            long length = Math.Max(1, (long)Math.Round(minutes * 60));
            s.current = activity;
            s.pending = "";
            s.startedUtc = utc;
            s.endsUtc = Math.Min(MaxUtc, utc + length);
            if (i == Eat)
                s.lastMealUtc = utc;
            if (i == Drink)
                s.lastDrinkUtc = utc;
            if (i == Sleep)
                s.awakeSeconds = 0;
            return true;
        }

        // A bounded slice resumes exactly from simulatedUtc. Physical travel and
        // reservations are not observable offline; the caller supplies feasible
        // activities. A null candidate means quiet waiting, never an unreachable trip.
        public static bool Advance(RoutineState s, long untilUtc, int availableMask,
                                   Action<string, long, long> interval = null, int maxEvents = BatchLimit)
        {
            CheckTime(s, untilUtc);
            if (!IsValid(s, s.species) || maxEvents <= 0)
                throw new ArgumentException("无法恢复作息存档或推进步数无效。");
            int work = 0;
            while (s.simulatedUtc < untilUtc && work++ < Math.Min(BatchLimit, maxEvents))
            {
                if (string.IsNullOrEmpty(s.current))
                {
                    string id = Choose(s, s.simulatedUtc, availableMask);
                    if (id == null)
                    {
                        Accrue(s, untilUtc, interval);
                        break;
                    }
                    if (!Enter(s, id, s.simulatedUtc, availableMask))
                        throw new InvalidOperationException("作息活动无法开始。");
                }
                Accrue(s, Math.Min(s.endsUtc, untilUtc), interval);
            }
            return s.simulatedUtc >= untilUtc;
        }
    }
}
