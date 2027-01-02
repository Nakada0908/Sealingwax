#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunNewGameRefillChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("実プレイ起動時の初期付与", 0f) == true) yield break;
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "373 Compute Shader と GPU インスタンシングが必要です。");

            var savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            Scene scene = default;
            WaxFluidDemo demo = null;
            try
            {
                scene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                demo = FindDemoInScene(scene);
                Require(demo != null, "373 Atelier に WaxFluidDemo が見つかりません。");
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(save, initializeNewGame: true);
                var state = demo.productState;
                Require(state.UnlockedColourIds.SetEquals(new[] { "red", "gold" }) && state.MoneyYen == 500
                    && state.Lots.Count == 2 && state.NextTransactionId == 2 && state.IsCommitted(1),
                    "373 初期解放・開始資金・在庫件数・取引番号が不一致です。");
                CheckStarterLot(state.Lots[0], WaxParticleColor.RedUnits);
                CheckStarterLot(state.Lots[1], WaxParticleColor.GoldUnits);
                string initial = WaxProductSave.Snapshot(state);
                var reloaded = save.Load();
                Require(save.Generation == 1 && WaxProductSave.Snapshot(reloaded) == initial
                    && !reloaded.TryInitializeNewGame(new WaxProductTransactions(reloaded, save))
                    && save.Generation == 1 && WaxProductSave.Snapshot(reloaded) == initial,
                    "373 初期付与の一括保存または再初期化の拒否に失敗しました。");
                onJudgmentLine?.Invoke("PASS 373 赤・金の解放と各5粒・500円の一括保存、再初期化の拒否");
                yield return null;

                if (reportProgress?.Invoke("投入パネルの色別無料補充", 0.5f) == true) yield break;
                var ui = demo.playCanvasUi;
                Require(ui.IsVisible && ui.ActivePanelState == WaxAtelierGuideState.LoadBeads
                    && ui.VisibleLoadLotCardCount == 2, "373 初期在庫が投入パネルに表示されていません。");
                var red = ui.LoadRefillRedButton;
                var gold = ui.LoadRefillGoldButton;
                Require(!red.gameObject.activeSelf && !gold.gameObject.activeSelf,
                    "373 開始時に無料補充が表示されています。");

                Require(state.Lots[0].TryConsume(0.9m), "373 赤を2粒に減らせませんでした。");
                state.MoneyYen = 300;
                demo.SyncPlayCanvasUi();
                string before = WaxProductSave.Snapshot(state);
                red.onClick.Invoke();
                Require(!red.gameObject.activeSelf && !red.interactable && !gold.gameObject.activeSelf
                    && WaxProductSave.Snapshot(state) == before && save.Generation == 1,
                    "373 所持金300円で無料補充が表示または実行されました。");

                state.MoneyYen = 299;
                demo.SyncPlayCanvasUi();
                Require(red.gameObject.activeInHierarchy && red.interactable && !gold.gameObject.activeSelf,
                    "373 赤だけが不足しているときの表示が不一致です。");
                red.onClick.Invoke();
                Require(!red.gameObject.activeSelf && !gold.gameObject.activeSelf
                    && state.Lots.Count == 3 && state.Lots[0].AmountGrams + state.Lots[2].AmountGrams == 1.5m
                    && ui.TryGetLoadLotCard(2, out _, out _, out string remaining, out _) && remaining == "残り 3粒",
                    "373 赤の不足分の補充または在庫カードの即時更新に失敗しました。");

                state.Lots.RemoveAt(1);
                demo.SyncPlayCanvasUi();
                Require(!red.gameObject.activeSelf && gold.gameObject.activeInHierarchy && gold.interactable,
                    "373 金だけが不足しているときの表示が不一致です。");
                gold.onClick.Invoke();
                Require(state.Lots.Count == 3, "373 金の補充後のロット件数が不一致です。");
                CheckStarterLot(state.Lots[2], WaxParticleColor.GoldUnits);
                Require(!gold.gameObject.activeSelf && state.MoneyYen == 299 && state.NextTransactionId == 4
                    && ui.TryGetLoadLotCard(2, out _, out _, out remaining, out _) && remaining == "残り 5粒"
                    && WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                    "373 金の補充・表示・残高または保存結果が不一致です。");
                onJudgmentLine?.Invoke("PASS 373 300円で補充拒否、299円で不足色だけを5粒まで補充し即時表示");
            }
            finally
            {
                if (demo != null)
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                }
                if (scene.IsValid()) EditorSceneManager.ClosePreviewScene(scene);
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                Directory.Delete(directory, true);
            }
        }

        private static void CheckStarterLot(WaxLot lot, Vector3Int units)
        {
            Require(lot.AmountGrams == 1.5m && lot.ColourTotals == WaxColorTotals.FromUnits(units, 5000)
                && lot.ShapeId == WaxShopCatalog.ShapeId && lot.KindRatios[WaxShopCatalog.Kind] == 1m
                && lot.GlitterKind == WaxShopCatalog.GlitterKind && lot.GlitterUnits == WaxShopCatalog.GlitterUnits
                && lot.IsReuse == WaxShopCatalog.IsReuse, "373 5粒分の単色ロットの量または属性が不一致です。");
        }
    }
}
#endif
