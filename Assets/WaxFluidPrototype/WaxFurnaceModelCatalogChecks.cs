#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxFurnaceModelCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("炉モデルカタログ", 0f) == true) yield break;

            CheckCatalogCoverage();
            onJudgmentLine?.Invoke("PASS 246c WaxFurnaceCatalog の全定義に対応するモデル項目と ModelKey 一致");

            CheckSupportHeightsAndScale();
            onJudgmentLine?.Invoke("PASS 246c 支持面の高さ（37.6 / 37.6 / 80.0）・ModelScale（0.001）・ステーション追随");

            CheckCandlePlacement();
            onJudgmentLine?.Invoke("PASS 246c キャンドル有無と配置（wooden-standard / quiet-kiln のみ、astral なし）");

            CheckResourcePathsMatchFiles();
            onJudgmentLine?.Invoke("PASS 246c Resources パスと FurnaceModels 配下4つの .glb 実在対応");

            yield return null;
        }

        private static void CheckCatalogCoverage()
        {
            var modelKeys = new HashSet<string>();
            foreach (var model in WaxFurnaceModelCatalog.All)
            {
                Require(model != null && !string.IsNullOrEmpty(model.ModelKey),
                    "246c モデルカタログに空の ModelKey があります。");
                Require(modelKeys.Add(model.ModelKey),
                    $"246c モデルカタログの ModelKey が重複しています: {model.ModelKey}");
            }

            Require(WaxFurnaceModelCatalog.All.Count == WaxFurnaceCatalog.All.Count,
                "246c WaxFurnaceCatalog と WaxFurnaceModelCatalog の件数が一致しません。");

            foreach (var furnace in WaxFurnaceCatalog.All)
            {
                var model = WaxFurnaceModelCatalog.Find(furnace.ModelKey);
                Require(model != null && model.ModelKey == furnace.ModelKey,
                    $"246c 炉定義 {furnace.FurnaceId} ({furnace.ModelKey}) に対応するモデル項目が見つかりません。");
                Require(WaxFurnaceModelCatalog.ForFurnace(furnace) == model,
                    $"246c ForFurnace({furnace.FurnaceId}) が Find 結果と一致しません。");
            }

            Require(WaxFurnaceModelCatalog.Find("unknown") == null &&
                WaxFurnaceModelCatalog.Find("") == null &&
                WaxFurnaceModelCatalog.Find(null) == null,
                "246c 不明・空・null の ModelKey で null が返りません。");
            Require(WaxFurnaceModelCatalog.ForFurnace(null) == WaxFurnaceModelCatalog.Default &&
                WaxFurnaceModelCatalog.EquippedModel(null) == WaxFurnaceModelCatalog.Default,
                "246c null 入力時のフォールバックが Default ではありません。");
        }

        private static void CheckSupportHeightsAndScale()
        {
            Require(Mathf.Approximately(WaxFurnaceModelCatalog.ModelScale, 0.001f),
                "246c ModelScale が 0.001f ではありません。");

            var wooden = WaxFurnaceModelCatalog.Find(WaxFurnaceCatalog.Find("wooden-standard").ModelKey);
            var quietKiln = WaxFurnaceModelCatalog.Find(WaxFurnaceCatalog.Find("quiet-kiln").ModelKey);
            var astral = WaxFurnaceModelCatalog.Find(WaxFurnaceCatalog.Find("astral").ModelKey);

            Require(wooden != null && Mathf.Approximately(wooden.SupportHeightMm, 37.6f),
                "246c wooden-standard の支持面高さが 37.6mm ではありません。");
            Require(quietKiln != null && Mathf.Approximately(quietKiln.SupportHeightMm, 37.6f),
                "246c quiet-kiln の支持面高さが 37.6mm ではありません。");
            Require(astral != null && Mathf.Approximately(astral.SupportHeightMm, 80.0f),
                "246c astral の支持面高さが 80.0mm ではありません。");

            float restBottomY = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonRestHeight;
            var motion = new WaxSpoonStationMotion();
            motion.SetFurnaceSupportHeight(wooden.SupportHeightMm);
            Vector3 expectedWooden = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(37.6f);
            Require(motion.FurnaceOffset == expectedWooden &&
                Mathf.Approximately(motion.FurnaceOffset.y + restBottomY, WaxWorkbenchStage.DeskTopY + 37.6f),
                "246c wooden-standard のステーション高さが支持面 37.6mm に一致しません。");

            Require(motion.Start(WaxSpoonStation.Furnace), "246c 炉ステーションへの移動を開始できません。");
            motion.Advance(WaxSpoonStationMotion.Duration);
            Require(!motion.IsMoving && motion.Offset == expectedWooden,
                "246c 到着後のスプーン位置が wooden-standard の支持面高さに一致しません。");

            Vector3 expectedAstral = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(80.0f);
            Require(motion.SetFurnaceSupportHeight(astral.SupportHeightMm) &&
                motion.Offset == expectedAstral &&
                Mathf.Approximately(motion.Offset.y + restBottomY, WaxWorkbenchStage.DeskTopY + 80.0f),
                "246c 炉切替後にスプーン高さが astral の支持面 80.0mm に追随しません。");
        }

        private static void CheckCandlePlacement()
        {
            var wooden = WaxFurnaceModelCatalog.Find(WaxFurnaceCatalog.Find("wooden-standard").ModelKey);
            var quietKiln = WaxFurnaceModelCatalog.Find(WaxFurnaceCatalog.Find("quiet-kiln").ModelKey);
            var astral = WaxFurnaceModelCatalog.Find(WaxFurnaceCatalog.Find("astral").ModelKey);

            Require(wooden != null && wooden.HasCandle && wooden.CandleOffsetMm == Vector3.zero,
                "246c wooden-standard のキャンドル設定が不正です。");
            Require(quietKiln != null && quietKiln.HasCandle && quietKiln.CandleOffsetMm == Vector3.zero,
                "246c quiet-kiln のキャンドル設定が不正です。");
            Require(astral != null && !astral.HasCandle,
                "246c astral にキャンドルが設定されています。");
        }

        private static void CheckResourcePathsMatchFiles()
        {
            string resourcesRoot = Path.Combine(Application.dataPath, "WaxFluidPrototype", "Resources");
            string furnaceDir = Path.Combine(resourcesRoot, "FurnaceModels");
            Require(Directory.Exists(furnaceDir),
                $"246c FurnaceModels ディレクトリが存在しません: {furnaceDir}");

            var expectedResources = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in WaxFurnaceModelCatalog.All)
            {
                Require(!string.IsNullOrEmpty(model.ResourcePath) && model.ResourcePath.StartsWith("FurnaceModels/", StringComparison.Ordinal),
                    $"246c ResourcePath が FurnaceModels/ 配下ではありません: {model.ResourcePath}");
                expectedResources.Add(model.ResourcePath);
                string glbPath = Path.Combine(resourcesRoot, model.ResourcePath + ".glb");
                Require(File.Exists(glbPath), $"246c GLB ファイルが存在しません: {glbPath}");
            }

            Require(WaxFurnaceModelCatalog.CandleResourcePath == "FurnaceModels/tea-light",
                $"246c キャンドルの ResourcePath が想定外です: {WaxFurnaceModelCatalog.CandleResourcePath}");
            expectedResources.Add(WaxFurnaceModelCatalog.CandleResourcePath);
            string candleGlbPath = Path.Combine(resourcesRoot, WaxFurnaceModelCatalog.CandleResourcePath + ".glb");
            Require(File.Exists(candleGlbPath), $"246c キャンドルの GLB ファイルが存在しません: {candleGlbPath}");

            string[] actualFiles = Directory.GetFiles(furnaceDir, "*.glb");
            Require(actualFiles.Length == 4,
                $"246c FurnaceModels 配下の .glb 件数が 4 件ではありません: {actualFiles.Length}");
            var actualResources = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in actualFiles)
                actualResources.Add("FurnaceModels/" + Path.GetFileNameWithoutExtension(file));

            Require(actualResources.SetEquals(expectedResources),
                "246c カタログの Resources パス集合が FurnaceModels 配下の4ファイルと一致しません。");
        }
    }
}
#endif
