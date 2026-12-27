namespace Sealingwax.Prototype
{
    internal static class WaxBuyback
    {
        internal static long PriceYen => WaxBalance.Current.BuybackPriceYen;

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
