using System;
using System.Linq;

namespace Sealingwax.Prototype
{
    internal static class WaxWorkshopAdapter
    {
        internal static long ParticlesForGrams(decimal grams)
            => (long)Math.Round(grams / WaxBeadMelting.GramsPerParticle);

        internal static decimal GramsForParticles(long particles)
            => particles * WaxBeadMelting.GramsPerParticle;

        internal static decimal AvailableBeads(WaxLot lot)
            => decimal.Truncate(lot.AmountGrams / WaxBeadMelting.GramsPerBead);

        internal static int TrayLoadCount(WaxLot lot, WaxBeadMelting melting, bool bulk)
        {
            int free = WaxBeadMelting.MaximumBeads - melting.LoadedBeadCount;
            int limit = bulk ? WaxBeadMelting.BeadsPerBatch : 1;
            return (int)Math.Min(AvailableBeads(lot), Math.Min(free, limit));
        }

        internal static bool TryLoadFromTray(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long lotId, WaxBeadMelting melting, WaxKind fallback, bool bulk)
        {
            lock (state)
            {
                var lot = state.FindLot(lotId);
                if (lot == null) return false;
                int count = TrayLoadCount(lot, melting, bulk);
                decimal grams = count * WaxBeadMelting.GramsPerBead;
                return melting.TryAddLot(lot, count, fallback, () => transactions.TryCommit(transactionId, () =>
                {
                    if (!lot.TryConsume(grams)) return false;
                    lot.LastUsedSeq = ++state.LotUseCounter;
                    if (lot.AmountGrams == 0m) state.Lots.Remove(lot);
                    return true;
                }));
            }
        }

        internal static bool TryPrepareBatch(WaxProductState state, WaxBeadMelting melting)
        {
            lock (state)
            {
                var lot = state.WorkshopBatch;
                return lot != null && melting.AddBatch(kindRatios: lot.KindRatios,
                    shapeIds: Enumerable.Repeat(lot.ShapeId, WaxBeadMelting.BeadsPerBatch).ToArray());
            }
        }

        internal static bool TryReserve(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long lotId, decimal grams)
        {
            lock (state)
            {
                if (state.WorkshopBatch != null || grams <= 0m) return false;
                var lot = state.FindLot(lotId);
                if (lot == null || grams > lot.AmountGrams) return false;

                return transactions.TryCommit(transactionId, () =>
                {
                    lot.LastUsedSeq = ++state.LotUseCounter;
                    if (grams == lot.AmountGrams)
                    {
                        state.Lots.Remove(lot);
                        state.WorkshopBatch = lot;
                    }
                    else
                    {
                        state.WorkshopBatch = lot.Split(state.NextLotId++, grams);
                    }
                    state.WorkshopBatchLoaded = false;
                    return true;
                });
            }
        }

        internal static bool TryMarkLoaded(WaxProductState state, WaxProductTransactions transactions,
            long transactionId)
        {
            lock (state)
            {
                if (state.WorkshopBatch == null || state.WorkshopBatchLoaded) return false;
                return transactions.TryCommit(transactionId, () =>
                {
                    state.WorkshopBatchLoaded = true;
                    return true;
                });
            }
        }

        internal static bool TryCancel(WaxProductState state, WaxProductTransactions transactions,
            long transactionId)
        {
            lock (state)
            {
                if (state.WorkshopBatch == null) return false;
                return transactions.TryCommit(transactionId, () => ReturnBatchToStock(state));
            }
        }

        internal static bool ReturnBatchToStock(WaxProductState state)
        {
            lock (state)
            {
                var batch = state.WorkshopBatch;
                if (batch == null) return false;

                state.AddOrMergeLot(batch);

                state.WorkshopBatch = null;
                state.WorkshopBatchLoaded = false;
                return true;
            }
        }
    }
}
