namespace Sealingwax.Prototype
{
    internal enum WaxScreenId { Workshop, Shop, Display, Blending }

    internal static class WaxScreenFlow
    {
        internal static bool TryGoTo(WaxProductState state, WaxScreenId screen)
        {
            if (state.CurrentScreen == screen) return false;
            state.CurrentScreen = screen;
            return true;
        }
    }
}
