namespace Sealingwax.Prototype
{
    internal static class WaxRequestDelivery
    {
        internal static bool TryDeliver(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long pieceId)
        {
            lock (state)
            {
                var request = WaxRequestCatalog.Current(state);
                if (request == null) return false;

                var piece = state.FinishedPieces.Find(piece => piece.PieceId == pieceId);
                if (piece == null || piece.Location != WaxPieceLocation.Hand) return false;
                if (WaxRequestCatalog.DominantColourId(piece.ColourTotals) != request.RequiredColourId) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    state.FinishedPieces.Remove(piece);
                    var progress = state.RequestProgress;
                    progress.ClearedRequestIds.Add(request.Id);
                    if (request.UnlockFeatureId != "") progress.UnlockedFeatureIds.Add(request.UnlockFeatureId);
                    progress.CurrentRequestId = WaxRequestCatalog.Current(state)?.Id ?? "";
                    return true;
                });
            }
        }
    }
}
