#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;
using static Sealingwax.Prototype.WaxShopLayout;

namespace Sealingwax.Prototype
{
    // 項目353：ショップの買い取り・ワックス注文・右カウンター近接ゲート・操作ガイド追随の検証。
    internal static class WaxShopFunctionsChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("買い取り・ワックス注文", 0f) == true) yield break;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                CheckBuyback(save);
                onJudgmentLine?.Invoke("PASS 353 買い取りで手元の完成品が消えて150円入金・再売/展示中/不在IDを無変更で拒否・保存往復一致");

                CheckWaxOrder(save);
                onJudgmentLine?.Invoke("PASS 353 ワックス注文の対象4種・価格表一致・所持金不足等の無変更拒否・即日納品ロット形式・保存往復一致");
                yield return null;

                if (reportProgress?.Invoke("右カウンター近接・操作ガイド", 0.5f) == true) yield break;
                CheckCounterProximityAndGuide();
                onJudgmentLine?.Invoke("PASS 353 右カウンター近接でのみ買い取り/注文パネル開閉・離脱クローズ・操作ガイド追随");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckBuyback(WaxProductSave save)
        {
            var state = new WaxProductState { MoneyYen = 200 };
            var first = CreateHandPiece(state.NextPieceId++, "rose", WaxParticleColor.RedUnits);
            var second = CreateHandPiece(state.NextPieceId++, "small", WaxParticleColor.GoldUnits);
            var displayed = CreateHandPiece(state.NextPieceId++, "rose", WaxParticleColor.PaletteUnits(3));
            displayed.Location = WaxPieceLocation.Displayed;
            state.FinishedPieces.Add(first);
            state.FinishedPieces.Add(second);
            state.FinishedPieces.Add(displayed);

            var transactions = new WaxProductTransactions(state, save);
            Require(WaxBuyback.PriceYen == 150, $"353 買取価格が150円ではありません: {WaxBuyback.PriceYen}");

            long initialTxId = state.NextTransactionId;
            long initialGen = save.Generation;
            Require(WaxBuyback.TrySellPiece(state, transactions, first.PieceId)
                && state.MoneyYen == 350
                && state.FinishedPieces.Count == 2
                && state.FindPiece(first.PieceId) == null
                && state.FindPiece(second.PieceId) != null
                && state.FindPiece(displayed.PieceId) != null
                && state.NextTransactionId == initialTxId + 1
                && save.Generation == initialGen + 1,
                "353 買い取り後の所持金・完成品在庫・取引ID・保存世代が不正です。");
            Require(WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                "353 買い取り後の保存と読込で状態が一致しません。");

            string before = WaxProductSave.Snapshot(state);
            long txBefore = state.NextTransactionId;
            long genBefore = save.Generation;
            Require(!WaxBuyback.TrySellPiece(state, transactions, first.PieceId)
                && !WaxBuyback.TrySellPiece(state, transactions, displayed.PieceId)
                && !WaxBuyback.TrySellPiece(state, transactions, state.NextPieceId + 10)
                && state.MoneyYen == 350
                && state.NextTransactionId == txBefore
                && save.Generation == genBefore
                && WaxProductSave.Snapshot(state) == before,
                "353 売却済み・展示中・存在しない完成品の買い取りを無変更で拒否できませんでした。");
        }

        private static WaxFinishedPiece CreateHandPiece(long pieceId, string headId, Vector3Int units)
            => new()
            {
                PieceId = pieceId,
                HeadId = headId,
                SizeMm = WaxStampHeightfield.Diameter,
                ColourTotals = WaxColorTotals.FromUnits(units, WaxBeadMelting.ParticlesPerBead),
                ParticleCount = WaxBeadMelting.ParticlesPerBead,
                GlitterKind = WaxGlitterKind.None,
                Location = WaxPieceLocation.Hand,
                CreatedSeq = pieceId,
            };

        private static void CheckWaxOrder(WaxProductSave save)
        {
            var expectedKinds = new[]
            {
                WaxKind.Runny,
                WaxKind.Tenacious,
                WaxKind.Sunflower,
                WaxKind.GlueGun,
            };
            Require(WaxShopPurchase.OrderableKinds.SequenceEqual(expectedKinds)
                && WaxShopPurchase.OrderableKinds.All(WaxShopPurchase.IsKindForSale)
                && !WaxShopPurchase.OrderableKinds.Contains(WaxKind.GlitterTenacious)
                && !WaxShopPurchase.IsKindForSale(WaxKind.GlitterTenacious),
                "353 ワックス注文の対象種類が IsKindForSale の4種と一致しません。");

            foreach (var sku in WaxShopCatalog.Colours)
            {
                foreach (var kind in WaxShopPurchase.OrderableKinds)
                {
                    Require(WaxShopPurchase.PriceFor(sku.ColourId, kind, 3) == sku.YenPerPiece * 3,
                        $"353 単価計算が不一致です: {sku.ColourId} {kind}");
                }
            }
            Require(WaxShopPurchase.PriceFor("gold", WaxKind.GlitterTenacious, 1) == null
                && WaxShopPurchase.PriceFor("unknown", WaxKind.Tenacious, 1) == null
                && WaxShopPurchase.PriceFor("red", WaxKind.Runny, 0) == null
                && WaxShopPurchase.PriceFor("red", WaxKind.Runny, -2) == null,
                "353 対象外・未知色・個数0以下の PriceFor が null を返しませんでした。");

            var state = new WaxProductState
            {
                MoneyYen = 0,
                UnlockedColourIds = { "red", "gold", "blue" },
            };
            var transactions = new WaxProductTransactions(state, save);

            long insufficientPrice = WaxShopPurchase.PriceFor("gold", WaxKind.GlueGun, 5).Value;
            state.MoneyYen = insufficientPrice - 1;
            string before = WaxProductSave.Snapshot(state);
            long txBefore = state.NextTransactionId;
            long genBefore = save.Generation;
            Require(!WaxShopPurchase.TryOrderWax(state, transactions, "gold", WaxKind.GlueGun, 5)
                && state.MoneyYen == insufficientPrice - 1
                && state.MoneyYen >= 0
                && state.Lots.Count == 0
                && state.NextTransactionId == txBefore
                && save.Generation == genBefore
                && WaxProductSave.Snapshot(state) == before,
                "353 所持金不足のワックス注文を無変更で拒否できませんでした。");

            Require(!WaxShopPurchase.TryOrderWax(state, transactions, "pink", WaxKind.Tenacious, 1)
                && !WaxShopPurchase.TryOrderWax(state, transactions, "gold", WaxKind.GlitterTenacious, 1)
                && !WaxShopPurchase.TryOrderWax(state, transactions, "red", WaxKind.Runny, 0)
                && !WaxShopPurchase.TryOrderWax(state, transactions, "unknown", WaxKind.Tenacious, 1)
                && state.MoneyYen >= 0
                && state.NextTransactionId == txBefore
                && save.Generation == genBefore
                && WaxProductSave.Snapshot(state) == before,
                "353 未解放色・対象外種類・個数0以下・未知色のワックス注文を無変更で拒否できませんでした。");

            var orders = new (string colourId, WaxKind kind, int pieces)[]
            {
                ("gold", WaxKind.GlueGun, 5),
                ("blue", WaxKind.Sunflower, 3),
                ("red", WaxKind.Runny, 2),
                ("red", WaxKind.Tenacious, 1),
            };
            long totalCost = orders.Sum(o => WaxShopPurchase.PriceFor(o.colourId, o.kind, o.pieces).Value);
            const long surplus = 75;
            state.MoneyYen = totalCost + surplus;

            long expectedRemaining = state.MoneyYen;
            for (int i = 0; i < orders.Length; i++)
            {
                var order = orders[i];
                long price = WaxShopPurchase.PriceFor(order.colourId, order.kind, order.pieces).Value;
                Require(WaxShopPurchase.TryOrderWax(state, transactions, order.colourId, order.kind, order.pieces),
                    $"353 ワックス注文に失敗しました: {order.colourId} {order.kind} × {order.pieces}");
                expectedRemaining -= price;
                Require(state.MoneyYen == expectedRemaining,
                    $"353 ワックス注文後の残高が不一致です: {order.colourId} {order.kind}");

                var sku = WaxShopCatalog.Find(order.colourId);
                var expectedTotals = WaxColorTotals.FromUnits(
                    WaxParticleColor.Palette[sku.PaletteIndex].Units,
                    (long)WaxBeadMelting.ParticlesPerBead * order.pieces);
                decimal expectedGrams = WaxBeadMelting.GramsPerBead * order.pieces;
                var lot = state.Lots[i];
                Require(lot.ShapeId == WaxShopCatalog.ShapeId
                    && lot.ShapeId == "octagon"
                    && lot.AmountGrams == expectedGrams
                    && lot.ColourTotals == expectedTotals
                    && lot.KindRatios.Count == 1
                    && lot.KindRatios[order.kind] == 1m
                    && lot.GlitterKind == WaxGlitterKind.None
                    && lot.GlitterUnits == 0
                    && !lot.IsReuse,
                    $"353 納品ロットの形式が不一致です: {order.colourId} {order.kind} × {order.pieces}");
            }

            Require(state.MoneyYen == surplus && state.Lots.Count == orders.Length,
                "353 全注文後の残高またはロット件数が不一致です。");
            Require(WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                "353 ワックス注文後の保存と読込で状態が一致しません。");
        }

        private static void CheckCounterProximityAndGuide()
        {
            string checkoutHint = WaxOperationGuide.ShopCheckoutCounterHint;
            Require(checkoutHint.Contains("会計はこちら")
                && checkoutHint.Contains(WaxOperationGuide.ShopCartButtonPrefix)
                && checkoutHint.Contains(WaxOperationGuide.ShopCheckoutButtonLabel)
                && checkoutHint.Contains(WaxOperationGuide.ShopBuybackButtonLabel)
                && checkoutHint.Contains(WaxOperationGuide.ShopWaxOrderButtonLabel)
                && WaxOperationGuide.ResolveShopCounterHint(nearCheckout: true, nearForge: false) == checkoutHint,
                $"353 右カウンター操作ガイドに買い取り・ワックス注文案内が含まれていません: {checkoutHint}");

            var scene = EditorSceneManager.OpenPreviewScene(WaxShopSceneBuilder.ScenePath);
            try
            {
                var room = scene.GetRootGameObjects().Single().transform;
                var controller = room.GetComponent<WaxShopController>();
                Require(controller != null, "353 WaxShopController が見つかりません。");

                Vector3 spawn = new(0f, WaxFirstPersonInteractions.EyeHeightFromFloorMm, SpawnZ);
                Vector3 forge = new(-1950f, 1600f, 2100f);
                Vector3 rightCenter = CounterCenter(CheckoutCounterIndex);
                Vector3 rightEdgeInside = rightCenter + new Vector3(0f, 1000f, -CounterReachMm);
                Vector3 rightEdgeOutside = rightEdgeInside - new Vector3(0f, 0f, 1f);
                Vector3 rightFront = new(1600f, 1600f, 2100f);

                foreach (var deniedPos in new[] { spawn, forge, rightEdgeOutside })
                {
                    controller.SetCameraPoseForTest(deniedPos, 0f, 0f);
                    Require(!controller.TryOpenBuybackPanel() && !controller.BuybackOpen
                        && !controller.TryOpenWaxOrderPanel() && !controller.WaxOrderOpen,
                        $"353 右カウンター非近接位置 {deniedPos} でパネルが開けました。");
                }

                foreach (var allowedPos in new[] { rightFront, rightEdgeInside })
                {
                    controller.SetCameraPoseForTest(allowedPos, 0f, 0f);
                    Require(controller.TryOpenBuybackPanel() && controller.BuybackOpen && !controller.WaxOrderOpen,
                        $"353 右カウンター近接位置 {allowedPos} で買い取りパネルが開けません。");
                    Require(controller.TryOpenWaxOrderPanel() && controller.WaxOrderOpen && !controller.BuybackOpen,
                        $"353 右カウンター近接位置 {allowedPos} でワックス注文パネルが開けません（または排他制御不正）。");
                }

                controller.SetCameraPoseForTest(spawn, 0f, 0f);
                Require(!controller.BuybackOpen && !controller.WaxOrderOpen,
                    "353 右カウンターから離れた後もパネルが開いたままです。");
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }
    }
}
#endif
