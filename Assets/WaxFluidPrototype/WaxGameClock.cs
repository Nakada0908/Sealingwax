namespace Sealingwax.Prototype
{
    internal static class WaxGameClock
    {
        internal const long SecondsPerGameDay = 600; // 暫定

        internal static long DayIndex(WaxProductState state)
            => state.GameTimeSeconds / SecondsPerGameDay + 1;

        internal static bool Advance(WaxProductState state, long seconds)
        {
            if (!state.ClockRunning || seconds <= 0) return false;
            state.GameTimeSeconds = checked(state.GameTimeSeconds + seconds);
            return true;
        }

        internal static bool TryAdvanceRealTime(WaxProductState state, ref double remainderSeconds, double deltaSeconds)
        {
            if (state == null || !state.ClockRunning || !(deltaSeconds > 0d) || double.IsInfinity(deltaSeconds))
                return false;

            remainderSeconds += deltaSeconds;
            long wholeSeconds = (long)remainderSeconds;
            if (wholeSeconds <= 0) return false;
            if (!Advance(state, wholeSeconds)) return false;
            remainderSeconds -= wholeSeconds;
            return true;
        }

        internal static void SetRunning(WaxProductState state, bool running)
            => state.ClockRunning = running;
    }
}
