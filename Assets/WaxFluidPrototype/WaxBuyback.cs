namespace Sealingwax.Prototype
{
    internal static class WaxBuyback
    {
        internal static long PriceYen => WaxBalance.Current.BuybackPriceYen;

        internal static bool TrySellPiece(WaxProductState state, WaxProductTransactions transactions,
            long pieceId)
        {
            if (state == null || transactions == null) return false;
            lock (state)
            {
                var piece = state.FindPiece(pieceId);
                if (piece == null || piece.Location != WaxPieceLocation.Hand) return false;

                return transactions.TryCommitNext(() =>
                {
                    var current = state.FindPiece(pieceId);
                    if (current == null || current.Location != WaxPieceLocation.Hand) return false;
                    if (!state.FinishedPieces.Remove(current)) return false;
                    state.MoneyYen += PriceYen;
                    return true;
                });
            }
        }

        internal static bool TrySellPiece(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId)
        {
            lock (state)
            {
                var piece = state.FindPiece(pieceId);
                if (piece == null || piece.Location != WaxPieceLocation.Hand) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.FinishedPieces.Remove(piece);
                    state.MoneyYen += PriceYen;
                    return true;
                });
            }
        }
    }
}
