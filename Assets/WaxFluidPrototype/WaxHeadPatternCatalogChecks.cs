#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPatternCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("量産柄ヘッドのカタログと購入・装備", 0f) == true) yield break;

            CheckCatalog();
            onJudgmentLine?.Invoke("PASS 241b ヘッド193件と柄リソース190件の件数・重複");

            Require(WaxHeadCatalog.Find("pattern-001") == null &&
                WaxHeadCatalog.Find("pattern-003") == null &&
                WaxHeadCatalog.Find("pattern-011") == null &&
                WaxHeadCatalog.Find("pattern-hoshimachi-tsuki") != null &&
                WaxHeadCatalog.Find("pattern-goben-no-ume") != null &&
                WaxHeadCatalog.Find("pattern-tabibito-no-rashinban") != null,
                "241b 代表柄3点のヘッドIDが不一致です。");
            CheckPattern("pattern-002", "朝凪の山");
            CheckPattern("pattern-190", "inline_skate");
            onJudgmentLine?.Invoke("PASS 241b 代表柄3点と量産柄の先頭・末尾の検索");

            CheckPurchaseAndEquip();
            onJudgmentLine?.Invoke("PASS 241b pattern-002 の購入と装備");
            yield return null;
        }

        private static void CheckCatalog()
        {
            Require(WaxHeadCatalog.All.Count == 193, "241b ヘッドの総数が193件ではありません。");
            var headIds = new HashSet<string>();
            var resources = new HashSet<string>();
            foreach (var head in WaxHeadCatalog.All)
            {
                Require(headIds.Add(head.HeadId), $"241b ヘッドIDが重複しています: {head.HeadId}");
                if (string.IsNullOrEmpty(head.PatternResource)) continue;
                Require(resources.Add(head.PatternResource), $"241b 柄リソースが重複しています: {head.PatternResource}");
            }
            Require(resources.Count == 190, "241b 柄リソースの総数が190件ではありません。");
        }

        private static void CheckPattern(string slug, string displayName)
        {
            var head = WaxHeadCatalog.Find(slug);
            Require(head != null && head.DisplayName == displayName && head.PatternResource == slug &&
                head.RadiusMm == 12.5f && head.PriceYen == 1500 && !head.IsDefaultOwned,
                $"241b {slug} のヘッド定義が不一致です。");
        }

        private static void CheckPurchaseAndEquip()
        {
            const string headId = "pattern-002";
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 1500 };
                var transactions = new WaxProductTransactions(state, save);
                Require(WaxHeadPurchase.TryBuyHead(state, transactions, 1, headId) &&
                    state.MoneyYen == 0 && state.OwnedHeadIds.Contains(headId),
                    "241b pattern-002 の購入に失敗しました。");
                Require(WaxHeadPurchase.TryEquipHead(state, transactions, 2, headId) &&
                    state.EquippedHeadId == headId && WaxHeadCatalog.EquippedDefinition(state).HeadId == headId,
                    "241b pattern-002 の装備に失敗しました。");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
