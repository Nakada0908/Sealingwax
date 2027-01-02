using System;

namespace Sealingwax.Prototype
{
    internal sealed class WaxProductTransactions
    {
        private readonly WaxProductState state;
        private readonly WaxProductSave save;
        private readonly Action beforeSave;

        internal WaxProductTransactions(WaxProductState state, WaxProductSave save)
            : this(state, save, null)
        {
        }

        private WaxProductTransactions(WaxProductState state, WaxProductSave save, Action beforeSave)
        {
            this.state = state;
            this.save = save;
            this.beforeSave = beforeSave;
        }

        // 取引IDを受け取る既存処理に、同じ保存・ロールバック範囲で追加の付与を組み込む。
        internal bool TryCommitNextWithGrant(Func<WaxProductTransactions, long, bool> operation, Action grant)
        {
            lock (state)
            {
                var transaction = new WaxProductTransactions(state, save, () =>
                {
                    grant();
                    state.NextTransactionId++;
                });
                return operation(transaction, state.NextTransactionId);
            }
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
                    beforeSave?.Invoke();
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
