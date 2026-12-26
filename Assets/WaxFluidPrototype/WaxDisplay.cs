namespace Sealingwax.Prototype
{
    internal static class WaxDisplay
    {
        internal static bool TryDisplay(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId)
            => TryMove(state, transactions, transactionId, pieceId, WaxPieceLocation.Hand, WaxPieceLocation.Displayed);

        internal static bool TryUndisplay(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId)
            => TryMove(state, transactions, transactionId, pieceId, WaxPieceLocation.Displayed, WaxPieceLocation.Hand);

        private static bool TryMove(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId, WaxPieceLocation from, WaxPieceLocation to)
        {
            lock (state)
            {
                var piece = state.FinishedPieces.Find(piece => piece.PieceId == pieceId);
                if (piece == null || piece.Location != from) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    piece.Location = to;
                    return true;
                });
            }
        }
    }
}
