namespace Sealingwax.Prototype
{
    internal sealed class WaxVisitOutcome
    {
        internal int Matches;
        internal int PurchaseProbabilityPercent;
        internal long PriceYen;
        internal int RollPercent;
        internal bool Sold;
    }

    internal static class WaxCustomerVisit
    {
        internal static int RollPercent(WaxProductState state, WaxFinishedPiece piece)
        {
            unchecked
            {
                ulong hash = Mix((ulong)state.SaleRollCounter);
                hash = Mix(hash ^ (ulong)piece.PieceId);
                hash = Mix(hash ^ (ulong)piece.CreatedSeq);
                return (int)(hash % 100);
            }
        }

        private static ulong Mix(ulong value)
        {
            unchecked
            {
                value += 0x9E3779B97F4A7C15UL;
                value = (value ^ (value >> 30)) * 0xBF58476D1CE4E5B9UL;
                value = (value ^ (value >> 27)) * 0x94D049BB133111EBUL;
                return value ^ (value >> 31);
            }
        }

        internal static bool TryRunVisit(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId, WaxCustomerPreference preference, bool isBubbleFree,
            out WaxVisitOutcome outcome)
        {
            lock (state)
            {
                outcome = null;
                if (preference == null) return false;
                var piece = state.FinishedPieces.Find(piece => piece.PieceId == pieceId);
                if (piece == null || piece.Location != WaxPieceLocation.Displayed) return false;

                var traits = WaxCustomerEvaluation.TraitsFromPiece(piece, isBubbleFree);
                var evaluation = WaxCustomerEvaluation.Evaluate(traits, preference);
                int roll = RollPercent(state, piece);
                bool sold = roll < evaluation.PurchaseProbabilityPercent;

                if (!transactions.TryCommit(transactionId, () =>
                {
                    state.SaleRollCounter++;
                    if (sold)
                    {
                        state.FinishedPieces.Remove(piece);
                        state.MoneyYen += evaluation.PriceYen;
                    }
                    return true;
                })) return false;

                outcome = new WaxVisitOutcome
                {
                    Matches = evaluation.Matches,
                    PurchaseProbabilityPercent = evaluation.PurchaseProbabilityPercent,
                    PriceYen = evaluation.PriceYen,
                    RollPercent = roll,
                    Sold = sold,
                };
                return true;
            }
        }
    }
}
