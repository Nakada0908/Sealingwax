namespace Sealingwax.Prototype
{
    internal static class WaxTutorial
    {
        internal static long StartingMoneyYen => WaxBalance.Current.StartingMoneyYen;
        internal static readonly string[] InitialColourIds = { "red", "gold" };
        internal static readonly string[] GrantColourIds =
        {
            "white", "blue", "green", "black", "pink", "purple", "orange", "brown",
            "yellow", "lightblue", "yellowgreen", "mint", "gray", "cream", "navy",
        };

        internal static bool TryInitializeNewGame(WaxProductState state, WaxProductTransactions transactions,
            long transactionId)
        {
            lock (state)
            {
                if (state.UnlockedColourIds.Contains("red")) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.UnlockedColourIds.UnionWith(InitialColourIds);
                    state.MoneyYen += StartingMoneyYen;
                    return true;
                });
            }
        }

        internal static bool TryCompleteTutorial(WaxProductState state, WaxProductTransactions transactions,
            long transactionId)
        {
            lock (state)
            {
                if (state.TutorialCompleted || !state.UnlockedColourIds.Contains("red")) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.TutorialCompleted = true;
                    state.FirstGrantDone = true;
                    state.UnlockedColourIds.UnionWith(GrantColourIds);
                    return true;
                });
            }
        }
    }
}
