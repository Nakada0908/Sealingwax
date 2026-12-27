using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxCustomColourPurchase
    {
        internal static long PriceYenPerPiece => WaxBalance.Current.CustomColourPricePerPieceYen;

        internal static bool TryBuyCustomColour(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, Color colour, int pieces)
        {
            if (pieces < 1 || !IsValidComponent(colour.r) || !IsValidComponent(colour.g) ||
                !IsValidComponent(colour.b)) return false;

            var units = WaxParticleColor.ToUnits(colour);
            if (units == Vector3Int.zero) return false;

            lock (state)
            {
                return WaxShopPurchase.TryBuyWax(state, transactions, transactionId, units,
                    WaxKind.Tenacious, pieces, PriceYenPerPiece * pieces);
            }
        }

        private static bool IsValidComponent(float value) => value >= 0f && value <= 1f;
    }
}
