using System;

namespace AnimalTwin
{
    // Natural durations are in minutes. The three duration points form a
    // triangular distribution. Minutes are unnormalized selection weights in time
    // units, calibrated with the actual 30-day event simulator. For instance,
    // many cat meals trigger grooming, contributing to the grooming time budget.
    internal sealed class RoutineSpec
    {
        public readonly string Id, Label;
        public readonly double Minutes, Short, Typical, Long;
        public double Mean => (Short + Typical + Long) / 3;

        public RoutineSpec(string id, string label, double minutes, double low, double mode, double high)
        {
            Id = id;
            Label = label;
            Minutes = minutes;
            Short = low;
            Typical = mode;
            Long = high;
        }
    }

    internal static class RoutineCatalog
    {
        internal const int Sleep = 0, Rest = 1, Watch = 2, Eat = 3, Drink = 4, Explore = 5, Groom = 6, Play = 7,
                           Scratch = 8, Litter = 9, Door = 10, Out = 11, Home = 12, Count = 13;

        internal static readonly RoutineSpec[] Cat = {
            new RoutineSpec("sleep", "睡眠", 750, 18, 35, 100),
            new RoutineSpec("rest", "安静休息", 355, 8, 18, 48),
            new RoutineSpec("watch", "观察周围", 292, 6, 14, 42),
            new RoutineSpec("eat", "进食", 75, 3, 7, 14),
            new RoutineSpec("drink", "饮水", 8, .25, .6, 1.8),
            new RoutineSpec("explore", "探索", 27, 1.2, 3.5, 8),
            new RoutineSpec("groom", "梳理毛发", 28, 2.5, 6, 15),
            new RoutineSpec("play", "玩耍", 10, .8, 2.5, 6),
            new RoutineSpec("scratch", "使用猫抓板", 3, .15, .4, 1),
            new RoutineSpec("litter", "使用猫砂盆", 5, .5, 1.2, 2.4),
            new RoutineSpec("door_wait", "门口等候", 0, .5, 2, 5),
            new RoutineSpec("outing", "模拟外出", 0, 12, 20, 44),
            new RoutineSpec("return_home", "归家", 0, .4, 1, 2.2),
        };
        internal static readonly RoutineSpec[] Dog = {
            new RoutineSpec("sleep", "睡眠", 740, 16, 38, 115),
            new RoutineSpec("rest", "安静休息", 353, 8, 23, 56),
            new RoutineSpec("watch", "观察周围", 234, 4, 11, 32),
            new RoutineSpec("eat", "进食", 17, 2, 6, 11),
            new RoutineSpec("drink", "饮水", 8, .25, .7, 1.8),
            new RoutineSpec("explore", "探索", 65, 2, 5, 12),
            new RoutineSpec("groom", "梳理毛发", 18, .8, 2.5, 5.5),
            new RoutineSpec("play", "玩耍", 18, 1, 4, 9),
            new RoutineSpec("scratch", "使用猫抓板", 0, .15, .4, 1),
            new RoutineSpec("litter", "使用猫砂盆", 0, .5, 1, 3),
            new RoutineSpec("door_wait", "门口等候", 4, .5, 1.5, 3),
            new RoutineSpec("outing", "模拟外出", 44, 12, 23, 44),
            new RoutineSpec("return_home", "归家", 2, .4, 1, 2.2),
        };
        internal static RoutineSpec[] For(string species) => species == "cat" ? Cat : Dog;
    }
}
