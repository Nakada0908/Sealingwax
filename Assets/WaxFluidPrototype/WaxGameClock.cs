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

        internal static void SetRunning(WaxProductState state, bool running)
            => state.ClockRunning = running;
    }
}
