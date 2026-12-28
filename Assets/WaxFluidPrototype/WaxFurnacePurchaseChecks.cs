#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxFurnacePurchaseChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("炉の購入と装備", 0f) == true) yield break;

            CheckCatalog();
            onJudgmentLine?.Invoke("PASS 246b 炉定義カタログと検索");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                CheckInitialStateAndFallback(Path.Combine(directory, "initial-" + WaxProductSave.FileName));
                onJudgmentLine?.Invoke("PASS 246b 初期状態（標準炉の所有・装備・購入拒否）とフォールバック");

                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 10_000 };
                var transactions = new WaxProductTransactions(state, save);

                CheckPurchaseAndEquip(state, transactions, save);
                onJudgmentLine?.Invoke("PASS 246b 炉の購入・装備・再購入/未知/残高不足/未所有/再送拒否・往復保存");

                CheckLegacySave(directory);
                onJudgmentLine?.Invoke("PASS 246b 旧セーブ（炉フィールド欠落・空）の読込・購入・装備・往復保存");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            yield return null;
        }

        private static void CheckCatalog()
        {
            var defaultFurnace = WaxFurnaceCatalog.Default;
            Require(defaultFurnace != null &&
                defaultFurnace.FurnaceId == "wooden-standard" &&
                defaultFurnace.DisplayName == "木製の標準炉" &&
                defaultFurnace.ModelKey == "pkg54-wooden" &&
                defaultFurnace.PriceYen == 0 &&
                defaultFurnace.IsDefaultOwned,
                "246b 標準炉の定義が不一致です。");
            Require(WaxFurnaceCatalog.Original.Count == 3 &&
                WaxFurnaceCatalog.Find("wooden-standard") == defaultFurnace,
                "246b カタログ件数または標準炉参照が不一致です。");

            var quietKiln = WaxFurnaceCatalog.Find("quiet-kiln");
            Require(quietKiln != null &&
                quietKiln.DisplayName == "霧青の角丸陶器炉" &&
                quietKiln.ModelKey == "pkg59-quiet-kiln" &&
                quietKiln.PriceYen == 3_000 &&
                !quietKiln.IsDefaultOwned,
                "246b quiet-kiln の定義が不一致です。");

            var astral = WaxFurnaceCatalog.Find("astral");
            Require(astral != null &&
                astral.DisplayName == "星環の封蝋炉" &&
                astral.ModelKey == "pkg48-astral" &&
                astral.PriceYen == 8_000 &&
                !astral.IsDefaultOwned,
                "246b astral の定義が不一致です。");

            Require(WaxFurnaceCatalog.Find("unknown") == null &&
                WaxFurnaceCatalog.Find("") == null &&
                WaxFurnaceCatalog.Find(null) == null,
                "246b 不明・空・null の炉IDで null が返りません。");
        }

        private static void CheckInitialStateAndFallback(string savePath)
        {
            var initial = new WaxProductState { MoneyYen = 5_000 };
            var save = new WaxProductSave(savePath);
            var transactions = new WaxProductTransactions(initial, save);

            Require(initial.OwnedFurnaceIds.SetEquals(new[] { "wooden-standard" }) &&
                initial.EquippedFurnaceId == "wooden-standard" &&
                WaxFurnaceCatalog.IsOwned(initial, "wooden-standard") &&
                !WaxFurnaceCatalog.IsOwned(initial, "quiet-kiln") &&
                !WaxFurnaceCatalog.IsOwned(initial, "astral") &&
                WaxFurnaceCatalog.EquippedDefinition(initial) == WaxFurnaceCatalog.Default,
                "246b 初期状態で wooden-standard を所有・装備していません。");

            string before = WaxProductSave.Snapshot(initial);
            Require(!WaxFurnacePurchase.TryBuyFurnace(initial, transactions, 1, "wooden-standard") &&
                WaxProductSave.Snapshot(initial) == before &&
                save.Generation == 0,
                "246b 初期所有の標準炉の購入を拒否できませんでした。");

            var empty = new WaxProductState { EquippedFurnaceId = "" };
            empty.OwnedFurnaceIds.Clear();
            Require(WaxFurnaceCatalog.EquippedDefinition(empty) == WaxFurnaceCatalog.Default &&
                empty.EquippedFurnaceId == "" &&
                empty.OwnedFurnaceIds.Count == 0,
                "246b 未設定状態で標準炉を返さないか、状態が変わりました。");

            var unknown = new WaxProductState { EquippedFurnaceId = "unknown" };
            Require(WaxFurnaceCatalog.EquippedDefinition(unknown) == WaxFurnaceCatalog.Default &&
                unknown.EquippedFurnaceId == "unknown",
                "246b 不明な装備IDで標準炉を返さないか、状態が変わりました。");

            var unowned = new WaxProductState { EquippedFurnaceId = "astral" };
            Require(WaxFurnaceCatalog.EquippedDefinition(unowned) == WaxFurnaceCatalog.Default &&
                unowned.EquippedFurnaceId == "astral",
                "246b 未所有の装備IDで標準炉を返さないか、状態が変わりました。");

            Require(WaxFurnaceCatalog.EquippedDefinition(null) == WaxFurnaceCatalog.Default &&
                !WaxFurnaceCatalog.IsOwned(null, "wooden-standard"),
                "246b state が null の場合のフォールバックが不一致です。");
        }

        private static void CheckPurchaseAndEquip(WaxProductState state,
            WaxProductTransactions transactions, WaxProductSave save)
        {
            // quiet-kiln 購入：所持金が 3,000 減り所有に入るが、装備は標準炉のまま。
            Require(WaxFurnacePurchase.TryBuyFurnace(state, transactions, 1, "quiet-kiln") &&
                state.MoneyYen == 7_000 &&
                state.OwnedFurnaceIds.SetEquals(new[] { "wooden-standard", "quiet-kiln" }) &&
                state.EquippedFurnaceId == "wooden-standard" &&
                WaxFurnaceCatalog.EquippedDefinition(state) == WaxFurnaceCatalog.Default &&
                save.Generation == 1,
                "246b quiet-kiln 購入後の所持金・所有・装備・保存世代が不一致です。");

            // 再購入・初期所有購入・未知/空/null・所持金不足（7,000 < 8,000）・再送は false で無変更。
            string before = WaxProductSave.Snapshot(state);
            Require(!WaxFurnacePurchase.TryBuyFurnace(state, transactions, 2, "quiet-kiln") &&
                !WaxFurnacePurchase.TryBuyFurnace(state, transactions, 3, "wooden-standard") &&
                !WaxFurnacePurchase.TryBuyFurnace(state, transactions, 4, "unknown") &&
                !WaxFurnacePurchase.TryBuyFurnace(state, transactions, 5, "") &&
                !WaxFurnacePurchase.TryBuyFurnace(state, transactions, 6, null) &&
                !WaxFurnacePurchase.TryBuyFurnace(state, transactions, 7, "astral") &&
                !WaxFurnacePurchase.TryBuyFurnace(state, transactions, 1, "quiet-kiln") &&
                !WaxFurnacePurchase.TryBuyFurnace(state, transactions, 1, "astral") &&
                WaxProductSave.Snapshot(state) == before,
                "246b 再購入・標準炉購入・不明ID・所持金不足・再送を拒否できませんでした。");

            // 未所有・不明/空/null の装備は false で無変更。
            Require(!WaxFurnacePurchase.TryEquipFurnace(state, transactions, 8, "astral") &&
                !WaxFurnacePurchase.TryEquipFurnace(state, transactions, 9, "unknown") &&
                !WaxFurnacePurchase.TryEquipFurnace(state, transactions, 10, "") &&
                !WaxFurnacePurchase.TryEquipFurnace(state, transactions, 11, null) &&
                WaxProductSave.Snapshot(state) == before,
                "246b 未所有または不明IDの装備を拒否できませんでした。");

            // 所有済み quiet-kiln への装備切替・冪等性・再送拒否。
            Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, 12, "quiet-kiln") &&
                state.EquippedFurnaceId == "quiet-kiln" &&
                WaxFurnaceCatalog.EquippedDefinition(state).FurnaceId == "quiet-kiln" &&
                WaxFurnaceCatalog.EquippedDefinition(state).ModelKey == "pkg59-quiet-kiln",
                "246b 所有済み quiet-kiln を装備できませんでした。");

            Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, 13, "quiet-kiln") &&
                state.EquippedFurnaceId == "quiet-kiln",
                "246b 装備中の炉の再装備が冪等になりませんでした。");

            before = WaxProductSave.Snapshot(state);
            Require(!WaxFurnacePurchase.TryEquipFurnace(state, transactions, 13, "wooden-standard") &&
                WaxProductSave.Snapshot(state) == before,
                "246b 同一取引IDでの装備再送を拒否できませんでした。");

            // 続けて astral を購入（装備は quiet-kiln のまま）。
            state.MoneyYen = 8_000;
            Require(WaxFurnacePurchase.TryBuyFurnace(state, transactions, 14, "astral") &&
                state.MoneyYen == 0 &&
                state.OwnedFurnaceIds.SetEquals(new[] { "wooden-standard", "quiet-kiln", "astral" }) &&
                state.EquippedFurnaceId == "quiet-kiln",
                "246b astral の購入結果が不一致です。");

            before = WaxProductSave.Snapshot(state);
            Require(!WaxFurnacePurchase.TryBuyFurnace(state, transactions, 15, "astral") &&
                WaxProductSave.Snapshot(state) == before,
                "246b astral の再購入を拒否できませんでした。");

            // astral -> wooden-standard -> quiet-kiln の切替と往復保存。
            Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, 16, "astral") &&
                state.EquippedFurnaceId == "astral" &&
                WaxFurnaceCatalog.EquippedDefinition(state).ModelKey == "pkg48-astral",
                "246b astral を装備できませんでした。");
            Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, 17, "wooden-standard") &&
                state.EquippedFurnaceId == "wooden-standard" &&
                WaxFurnaceCatalog.EquippedDefinition(state) == WaxFurnaceCatalog.Default,
                "246b wooden-standard へ戻せませんでした。");
            Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, 18, "quiet-kiln") &&
                state.EquippedFurnaceId == "quiet-kiln",
                "246b quiet-kiln へ再切替できませんでした。");

            string snapshot = WaxProductSave.Snapshot(state);
            var loaded = save.Load();
            Require(loaded.MoneyYen == state.MoneyYen &&
                loaded.OwnedFurnaceIds.SetEquals(new[] { "wooden-standard", "quiet-kiln", "astral" }) &&
                loaded.EquippedFurnaceId == "quiet-kiln" &&
                WaxFurnaceCatalog.EquippedDefinition(loaded).FurnaceId == "quiet-kiln" &&
                WaxFurnaceCatalog.EquippedDefinition(loaded).ModelKey == "pkg59-quiet-kiln" &&
                WaxProductSave.Snapshot(loaded) == snapshot,
                "246b 保存と読込の往復で所有炉または装備が一致しません。");
        }

        private static void CheckLegacySave(string directory)
        {
            // 炉フィールドが欠落した旧セーブ
            string legacyPath = Path.Combine(directory, "legacy-save.json");
            var legacySave = new WaxProductSave(legacyPath);
            legacySave.Save(new WaxProductState { MoneyYen = 5_000 });

            var json = JObject.Parse(File.ReadAllText(legacyPath));
            var stateJson = (JObject)json["State"];
            Require(stateJson.Remove("OwnedFurnaceIds") && stateJson.Remove("EquippedFurnaceId"),
                "246b 検証用セーブから炉フィールドを削除できませんでした。");
            File.WriteAllText(legacyPath, json.ToString());

            var loaded = legacySave.Load();
            Require(loaded.OwnedFurnaceIds.SetEquals(new[] { "wooden-standard" }) &&
                loaded.EquippedFurnaceId == "wooden-standard" &&
                WaxFurnaceCatalog.IsOwned(loaded, "wooden-standard") &&
                WaxFurnaceCatalog.EquippedDefinition(loaded) == WaxFurnaceCatalog.Default,
                "246b 旧セーブ読込時に標準炉の所有・装備になりません。");

            var transactions = new WaxProductTransactions(loaded, legacySave);
            Require(!WaxFurnacePurchase.TryBuyFurnace(loaded, transactions, 1, "wooden-standard"),
                "246b 旧セーブ読込後に標準炉を購入できてしまいました。");
            Require(WaxFurnacePurchase.TryBuyFurnace(loaded, transactions, 2, "quiet-kiln") &&
                loaded.MoneyYen == 2_000 &&
                loaded.OwnedFurnaceIds.SetEquals(new[] { "wooden-standard", "quiet-kiln" }) &&
                loaded.EquippedFurnaceId == "wooden-standard",
                "246b 旧セーブ読込後の quiet-kiln 購入に失敗しました。");
            Require(WaxFurnacePurchase.TryEquipFurnace(loaded, transactions, 3, "quiet-kiln") &&
                loaded.EquippedFurnaceId == "quiet-kiln",
                "246b 旧セーブ読込後の quiet-kiln 装備に失敗しました。");
            Require(WaxProductSave.Snapshot(legacySave.Load()) == WaxProductSave.Snapshot(loaded),
                "246b 旧セーブの保存と読込の往復で炉状態が一致しません。");

            // OwnedFurnaceIds が空配列・EquippedFurnaceId が空文字のセーブ
            string emptyPath = Path.Combine(directory, "empty-furnace-save.json");
            var emptySave = new WaxProductSave(emptyPath);
            emptySave.Save(new WaxProductState { MoneyYen = 3_000 });
            var emptyJson = JObject.Parse(File.ReadAllText(emptyPath));
            var emptyStateJson = (JObject)emptyJson["State"];
            emptyStateJson["OwnedFurnaceIds"] = new JArray();
            emptyStateJson["EquippedFurnaceId"] = "";
            File.WriteAllText(emptyPath, emptyJson.ToString());

            var loadedEmpty = emptySave.Load();
            Require(loadedEmpty.OwnedFurnaceIds.SetEquals(new[] { "wooden-standard" }) &&
                loadedEmpty.EquippedFurnaceId == "wooden-standard" &&
                WaxFurnaceCatalog.EquippedDefinition(loadedEmpty) == WaxFurnaceCatalog.Default,
                "246b 空の炉フィールド読込時に標準炉の所有・装備になりません。");
        }
    }
}
#endif
