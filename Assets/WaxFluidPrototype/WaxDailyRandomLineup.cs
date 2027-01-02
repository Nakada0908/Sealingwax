using System;
using System.Collections.Generic;

namespace Sealingwax.Prototype
{
    // カテゴリ別の候補プールから、ゲーム内日付をシードに決定的に N 件を抽選し、
    // 未所持プールを優先して残りを所持済みプールから埋める汎用仕組み。
    internal static class WaxDailyRandomLineup
    {
        private const ulong OwnedFallbackDomain = 0x517CC1B727220A95UL;

        internal static List<string> Draw(string categoryId, long dayIndex,
            IReadOnlyList<string> candidateIds, IEnumerable<string> ownedIds, int count)
        {
            if (count <= 0 || candidateIds == null || candidateIds.Count == 0)
                return new List<string>();

            var ownedSet = new HashSet<string>(StringComparer.Ordinal);
            if (ownedIds != null)
            {
                foreach (string id in ownedIds)
                {
                    if (!string.IsNullOrEmpty(id)) ownedSet.Add(id);
                }
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var unownedPool = new List<string>();
            var ownedPool = new List<string>();
            for (int i = 0; i < candidateIds.Count; i++)
            {
                string id = candidateIds[i];
                if (string.IsNullOrEmpty(id) || !seen.Add(id)) continue;
                if (ownedSet.Contains(id)) ownedPool.Add(id);
                else unownedPool.Add(id);
            }

            int totalAvailable = unownedPool.Count + ownedPool.Count;
            int target = Math.Min(count, totalAvailable);
            var result = new List<string>(target);
            if (target == 0) return result;

            ulong hash = MixString(WaxCustomerVisit.Mix((ulong)dayIndex), categoryId);
            int fromUnowned = Math.Min(target, unownedPool.Count);
            TakeDeterministic(unownedPool, fromUnowned, ref hash, result);

            int remaining = target - result.Count;
            if (remaining > 0)
            {
                hash = WaxCustomerVisit.Mix(hash ^ OwnedFallbackDomain);
                TakeDeterministic(ownedPool, remaining, ref hash, result);
            }

            return result;
        }

        internal static List<string> Peek(WaxProductState state, string categoryId,
            IReadOnlyList<string> candidateIds, IEnumerable<string> ownedIds, int count)
        {
            lock (state)
            {
                long day = WaxGameClock.DayIndex(state);
                var existing = FindRecord(state.RandomShopState.DailyLineups, categoryId, day);
                if (IsRecordValid(existing, candidateIds, count)) return new List<string>(existing.ItemIds);
                return Draw(categoryId, day, candidateIds, ownedIds, count);
            }
        }

        internal static List<string> GetOrCreate(WaxProductState state, string categoryId,
            IReadOnlyList<string> candidateIds, IEnumerable<string> ownedIds, int count)
        {
            lock (state)
            {
                long day = WaxGameClock.DayIndex(state);
                var existing = FindRecord(state.RandomShopState.DailyLineups, categoryId, day);
                if (IsRecordValid(existing, candidateIds, count)) return new List<string>(existing.ItemIds);

                var drawn = Draw(categoryId, day, candidateIds, ownedIds, count);
                SaveRecord(state.RandomShopState.DailyLineups, categoryId, day, drawn);
                return new List<string>(drawn);
            }
        }

        internal static bool TryEnsureSaved(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string categoryId, IReadOnlyList<string> candidateIds,
            IEnumerable<string> ownedIds, int count, out List<string> lineup)
        {
            lineup = null;
            if (string.IsNullOrEmpty(categoryId)) return false;

            lock (state)
            {
                long day = WaxGameClock.DayIndex(state);
                var existing = FindRecord(state.RandomShopState.DailyLineups, categoryId, day);
                if (IsRecordValid(existing, candidateIds, count))
                    return false;

                var drawn = Draw(categoryId, day, candidateIds, ownedIds, count);
                if (!transactions.TryCommit(transactionId, () =>
                {
                    SaveRecord(state.RandomShopState.DailyLineups, categoryId, day, drawn);
                    return true;
                })) return false;

                lineup = new List<string>(drawn);
                return true;
            }
        }

        internal static void EnsureRecordedForDay(WaxProductState state, string categoryId,
            long dayIndex, IReadOnlyList<string> itemIds)
        {
            if (string.IsNullOrEmpty(categoryId)) return;
            var lineups = state.RandomShopState.DailyLineups;
            if (FindRecord(lineups, categoryId, dayIndex) != null) return;
            SaveRecord(lineups, categoryId, dayIndex, itemIds);
        }

        internal static ulong MixString(ulong hash, string text)
        {
            if (string.IsNullOrEmpty(text)) return WaxCustomerVisit.Mix(hash);
            for (int i = 0; i < text.Length; i++)
                hash = WaxCustomerVisit.Mix(hash ^ text[i]);
            return hash;
        }

        private static void TakeDeterministic(List<string> pool, int takeCount,
            ref ulong hash, List<string> destination)
        {
            for (int i = 0; i < takeCount; i++)
            {
                hash = WaxCustomerVisit.Mix(hash);
                int remaining = pool.Count - i;
                int pick = i + (int)(hash % (ulong)remaining);
                string chosen = pool[pick];
                pool[pick] = pool[i];
                pool[i] = chosen;
                destination.Add(chosen);
            }
        }

        private static bool IsRecordValid(WaxDailyLineupRecord record,
            IReadOnlyList<string> candidateIds, int count)
        {
            if (record == null || record.ItemIds == null) return false;
            int maxCount = Math.Max(0, count);
            var allowed = new HashSet<string>(StringComparer.Ordinal);
            if (candidateIds != null)
            {
                for (int i = 0; i < candidateIds.Count; i++)
                {
                    string id = candidateIds[i];
                    if (!string.IsNullOrEmpty(id)) allowed.Add(id);
                }
            }
            if (maxCount == 0 || allowed.Count == 0) return record.ItemIds.Count == 0;
            if (record.ItemIds.Count == 0 || record.ItemIds.Count > maxCount) return false;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < record.ItemIds.Count; i++)
            {
                string id = record.ItemIds[i];
                if (string.IsNullOrEmpty(id) || !allowed.Contains(id) || !seen.Add(id)) return false;
            }
            return true;
        }

        private static WaxDailyLineupRecord FindRecord(List<WaxDailyLineupRecord> lineups,
            string categoryId, long dayIndex)
        {
            for (int i = 0; i < lineups.Count; i++)
            {
                var record = lineups[i];
                if (record.DayIndex == dayIndex && record.CategoryId == categoryId)
                    return record;
            }
            return null;
        }

        private static void SaveRecord(List<WaxDailyLineupRecord> lineups,
            string categoryId, long dayIndex, IReadOnlyList<string> itemIds)
        {
            lineups.RemoveAll(record => record.CategoryId == categoryId);
            var copy = new List<string>(itemIds?.Count ?? 0);
            if (itemIds != null)
            {
                for (int i = 0; i < itemIds.Count; i++)
                    copy.Add(itemIds[i]);
            }
            lineups.Add(new WaxDailyLineupRecord
            {
                CategoryId = categoryId,
                DayIndex = dayIndex,
                ItemIds = copy,
            });
        }
    }
}
