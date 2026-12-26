namespace Sealingwax.Prototype
{
    internal static class WaxBuyback
    {
        internal const long PriceYen = 150;   // 暫定

        internal static bool TrySellPiece(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId)
        {
            lock (state)
            {
                var piece = state.FinishedPieces.Find(piece => piece.PieceId == pieceId);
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
