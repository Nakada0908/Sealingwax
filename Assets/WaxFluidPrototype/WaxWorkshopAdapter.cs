using System;

namespace Sealingwax.Prototype
{
    internal static class WaxWorkshopAdapter
    {
        internal static long ParticlesForGrams(decimal grams)
            => (long)Math.Round(grams / WaxBeadMelting.GramsPerParticle);

        internal static decimal GramsForParticles(long particles)
            => particles * WaxBeadMelting.GramsPerParticle;

        internal static bool TryPrepareBatch(WaxProductState state, WaxBeadMelting melting)
        {
            lock (state)
            {
                var lot = state.WorkshopBatch;
                return lot != null && melting.AddBatch(kindRatios: lot.KindRatios);
            }
        }

        internal static bool TryReserve(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, long lotId, decimal grams)
        {
            lock (state)
            {
                if (state.WorkshopBatch != null || grams <= 0m) return false;
                var lot = state.Lots.Find(item => item.LotId == lotId);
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

                bool merged = false;
                foreach (var lot in state.Lots)
                {
                    if (!lot.Add(batch)) continue;
                    merged = true;
                    break;
                }
                if (!merged) state.Lots.Add(batch);

                state.WorkshopBatch = null;
                state.WorkshopBatchLoaded = false;
                return true;
            }
        }
    }
}
