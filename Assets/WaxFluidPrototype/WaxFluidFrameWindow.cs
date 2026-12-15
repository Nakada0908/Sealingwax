using System;

namespace Sealingwax.Prototype
{
    // Main-thread frame intervals, including render/GPU/vSync waits; not exclusive CPU or GPU work time.
    internal sealed class WaxFluidFrameWindow
    {
        internal const int Capacity = 300;
        internal const double BudgetMs = 1000.0 / 60.0;
        private readonly double[] samples = new double[Capacity];
        private readonly double[] sorted = new double[Capacity];
        private int next;
        private double previousTime = double.NaN;

        internal int Count { get; private set; }

        internal void Clear()
        {
            Count = 0;
            next = 0;
            SkipInterval();
        }

        // Keep completed samples across a reset between repeat strokes.
        internal void SkipInterval() => previousTime = double.NaN;

        internal void Record(double now)
        {
            if (!double.IsNaN(previousTime))
            {
                double milliseconds = (now - previousTime) * 1000.0;
                if (milliseconds > 0 && !double.IsInfinity(milliseconds))
                {
                    samples[next] = milliseconds;
                    next = (next + 1) % Capacity;
                    Count = Math.Min(Count + 1, Capacity);
                }
            }
            previousTime = now;
        }

        internal (double median, double p95, double averageFps, int overBudget) Summarize()
        {
            if (Count == 0)
            {
                return (0, 0, 0, 0);
            }

            double sum = 0;
            int over = 0;
            for (int i = 0; i < Count; i++)
            {
                double sample = samples[i];
                sorted[i] = sample;
                sum += sample;
                if (sample > BudgetMs)
                {
                    over++;
                }
            }
            Array.Sort(sorted, 0, Count);
            double median = Count % 2 == 0
                ? (sorted[Count / 2 - 1] + sorted[Count / 2]) * 0.5
                : sorted[Count / 2];
            // Nearest-rank p95: rank ceil(0.95 * N), with a zero-based array index.
            double p95 = sorted[(int)Math.Ceiling(Count * 0.95) - 1];
            return (median, p95, 1000.0 * Count / sum, over);
        }
    }
}
