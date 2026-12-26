#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPurchaseChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ヘッドの購入と装備", 0f) == true) yield break;

            CheckCatalog();
            onJudgmentLine?.Invoke("PASS 240 ヘッド定義カタログと検索");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                CheckEquippedDefinitionFallback();
                onJudgmentLine?.Invoke("PASS 240 EquippedDefinition の既定フォールバック");

                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 1_500 };
                var transactions = new WaxProductTransactions(state, save);

                CheckPurchase(state, transactions);
                onJudgmentLine?.Invoke("PASS 240 ヘッドの購入と購入条件の検証");

                CheckResendPrevention(Path.Combine(directory, "resend-" + WaxProductSave.FileName));
                onJudgmentLine?.Invoke("PASS 240 同一取引IDの再送による二重購入防止");

                CheckEquipAndPersistence(state, transactions, save);
                onJudgmentLine?.Invoke("PASS 240 ヘッドの装備・冪等性・保存と読込の往復");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield return null;
        }

        private static void CheckCatalog()
        {
            var defaultHead = WaxHeadCatalog.Default;
            Require(defaultHead != null && defaultHead.HeadId == "default" &&
                defaultHead.RadiusMm == 12.5f && defaultHead.DiameterMm == 25.0f &&
                defaultHead.PriceYen == 0 && defaultHead.IsDefaultOwned,
                "240 既定ヘッドの定義が不一致です。");
            Require(WaxHeadCatalog.All.Count == 3 && WaxHeadCatalog.Find("default") == defaultHead,
                "240 カタログ件数または既定ヘッド参照が不一致です。");

            var small = WaxHeadCatalog.Find("small");
            Require(small != null && small.RadiusMm == 10.0f && small.DiameterMm == 20.0f &&
                small.PriceYen == 800 && !small.IsDefaultOwned,
                "240 small ヘッドの定義が不一致です。");

            var large = WaxHeadCatalog.Find("large");
            Require(large != null && large.RadiusMm == 15.0f && large.DiameterMm == 30.0f &&
                large.PriceYen == 1200 && !large.IsDefaultOwned,
                "240 large ヘッドの定義が不一致です。");

            Require(WaxHeadCatalog.Find("unknown") == null &&
                WaxHeadCatalog.Find("") == null &&
                WaxHeadCatalog.Find(null) == null,
                "240 不明・空・null のヘッドIDで null が返りません。");
        }

        private static void CheckEquippedDefinitionFallback()
        {
            var empty = new WaxProductState();
            Require(empty.EquippedHeadId == "" &&
                WaxHeadCatalog.EquippedDefinition(empty) == WaxHeadCatalog.Default &&
                empty.EquippedHeadId == "",
                "240 未装備状態で既定ヘッドを返さないか、状態が変わりました。");

            var unknown = new WaxProductState { EquippedHeadId = "unknown" };
            Require(WaxHeadCatalog.EquippedDefinition(unknown) == WaxHeadCatalog.Default &&
                unknown.EquippedHeadId == "unknown",
                "240 不明な装備IDで既定ヘッドを返さないか、状態が変わりました。");

            Require(WaxHeadCatalog.EquippedDefinition(null) == WaxHeadCatalog.Default,
                "240 state が null の場合に既定ヘッドが返りません。");
        }

        private static void CheckPurchase(WaxProductState state, WaxProductTransactions transactions)
        {
            Require(WaxHeadPurchase.TryBuyHead(state, transactions, 1, "small") &&
                state.MoneyYen == 700 &&
                state.OwnedHeadIds.SetEquals(new[] { "small" }),
                "240 small の購入後の残高または所持ヘッドが不一致です。");

            string before = WaxProductSave.Snapshot(state);
            Require(!WaxHeadPurchase.TryBuyHead(state, transactions, 2, "small") &&
                !WaxHeadPurchase.TryBuyHead(state, transactions, 3, "default") &&
                !WaxHeadPurchase.TryBuyHead(state, transactions, 4, "unknown") &&
                !WaxHeadPurchase.TryBuyHead(state, transactions, 5, "large") &&
                !WaxHeadPurchase.TryBuyHead(state, transactions, 1, "small") &&
                WaxProductSave.Snapshot(state) == before,
                "240 再購入・既定購入・不明ID・残高不足・再送を拒否できませんでした。");
        }

        private static void CheckResendPrevention(string savePath)
        {
            var save = new WaxProductSave(savePath);
            var state = new WaxProductState { MoneyYen = 2_500 };
            var transactions = new WaxProductTransactions(state, save);

            Require(WaxHeadPurchase.TryBuyHead(state, transactions, 1, "small") &&
                state.MoneyYen == 1_700 &&
                state.OwnedHeadIds.SetEquals(new[] { "small" }),
                "240 再送検証用の small 購入に失敗しました。");

            string before = WaxProductSave.Snapshot(state);
            Require(!WaxHeadPurchase.TryBuyHead(state, transactions, 1, "large") &&
                state.MoneyYen == 1_700 &&
                state.OwnedHeadIds.SetEquals(new[] { "small" }) &&
                WaxProductSave.Snapshot(state) == before,
                "240 同じ transactionId で別ヘッドが購入されました。");
        }

        private static void CheckEquipAndPersistence(WaxProductState state,
            WaxProductTransactions transactions, WaxProductSave save)
        {
            string before = WaxProductSave.Snapshot(state);
            Require(!WaxHeadPurchase.TryEquipHead(state, transactions, 6, "large") &&
                !WaxHeadPurchase.TryEquipHead(state, transactions, 7, "unknown") &&
                WaxProductSave.Snapshot(state) == before,
                "240 未所持または不明IDの装備を拒否できませんでした。");

            Require(WaxHeadPurchase.TryEquipHead(state, transactions, 8, "small") &&
                state.EquippedHeadId == "small",
                "240 所持済み small を装備できませんでした。");
            var equippedSmall = WaxHeadCatalog.EquippedDefinition(state);
            Require(equippedSmall.HeadId == "small" && equippedSmall.DiameterMm == 20.0f,
                "240 small 装備時の EquippedDefinition が不一致です。");

            Require(WaxHeadPurchase.TryEquipHead(state, transactions, 9, "small") &&
                state.EquippedHeadId == "small",
                "240 装備中ヘッドの再装備が冪等になりませんでした。");

            Require(WaxHeadPurchase.TryEquipHead(state, transactions, 10, "default") &&
                state.EquippedHeadId == "default" &&
                WaxHeadCatalog.EquippedDefinition(state) == WaxHeadCatalog.Default,
                "240 default を装備できませんでした。");

            Require(WaxHeadPurchase.TryEquipHead(state, transactions, 11, "small") &&
                state.EquippedHeadId == "small",
                "240 small への再切替ができませんでした。");

            string snapshot = WaxProductSave.Snapshot(state);
            var loaded = save.Load();
            Require(loaded.MoneyYen == state.MoneyYen &&
                loaded.OwnedHeadIds.SetEquals(new[] { "small" }) &&
                loaded.EquippedHeadId == "small" &&
                WaxHeadCatalog.EquippedDefinition(loaded).HeadId == "small" &&
                WaxHeadCatalog.EquippedDefinition(loaded).DiameterMm == 20.0f &&
                WaxProductSave.Snapshot(loaded) == snapshot,
                "240 保存と読込の往復で所持ヘッドまたは装備が一致しません。");
        }
    }
}
#endif
