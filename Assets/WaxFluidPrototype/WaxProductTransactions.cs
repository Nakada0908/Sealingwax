using System;

namespace Sealingwax.Prototype
{
    internal sealed class WaxProductTransactions
    {
        private readonly WaxProductState state;
        private readonly WaxProductSave save;

        internal WaxProductTransactions(WaxProductState state, WaxProductSave save)
        {
            this.state = state;
            this.save = save;
        }

        // 取引番号も保存対象に含め、失敗時は次の番号を消費しない。
        internal bool TryCommitNext(Func<bool> apply)
        {
            lock (state)
            {
                return TryCommit(state.NextTransactionId, () =>
                {
                    if (!apply()) return false;
                    state.NextTransactionId++;
                    return true;
                });
            }
        }

        internal bool TryCommit(long transactionId, Func<bool> apply)
        {
            lock (state)
            {
                if (state.IsCommitted(transactionId)) return false;

                // 適用や保存が失敗した場合は、再試行できるよう製品状態を戻す。
                string before = WaxProductSave.Snapshot(state);
                bool committed = false;
                try
                {
                    if (!apply()) return false;
                    state.RecordCommit(transactionId);
                    save.Save(state);
                    committed = true;
                    return true;
                }
                finally
                {
                    if (!committed) WaxProductSave.Restore(state, before);
                }
            }
        }
    }
}
