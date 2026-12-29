#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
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
            onJudgmentLine?.Invoke("PASS 246c 支持面の高さ（基礎 37.6 / 37.6 / 80.0・実効 28.2 / 28.2 / 60.0）・ModelScale（1000）・ステーション追随");

            CheckCandlePlacement();
            onJudgmentLine?.Invoke("PASS 246c キャンドル有無と配置（wooden-standard / quiet-kiln のみ、astral なし）");

            CheckResourcePathsMatchFiles();
            onJudgmentLine?.Invoke("PASS 246c Resources パスと FurnaceModels 配下4つの .glb 実在対応");

            yield return null;
        }

        internal static IEnumerable<object> RunAllFurnaces(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("全炉のモデル読み込みと装備切り替え", 0f) == true) yield break;

            var candleKeys = new HashSet<string>
            {
                "pkg54-wooden", "pkg59-quiet-kiln", "pkg60-001", "pkg60-007", "pkg60-013",
                "pkg60-019", "pkg60-030", "pkg60-036", "pkg60-048",
            };
            // 277 の14件照合は従来の3炉と277試験導入11炉が対象。284追加分は RunElectricFurnaces で全体を検証する。
            var targetFurnaces = WaxFurnaceCatalog.Original.Concat(WaxFurnaceCatalog.Trial277).ToArray();
            var targetModels = WaxFurnaceModelCatalog.All.Except(WaxFurnaceModelCatalog.ElectricTrial284).ToArray();
            Require(targetFurnaces.Length == 14 && targetModels.Length == 14,
                "277 炉とモデルの登録件数が14件ずつではありません。");
            Require(Resources.Load<GameObject>(WaxFurnaceModelCatalog.CandleResourcePath) != null,
                "277 ティーライトを読み込めません。");
            foreach (var model in targetModels)
            {
                Require(Resources.Load<GameObject>(model.ResourcePath) != null,
                    $"277 GLB を読み込めません: {model.ResourcePath}");
                Require(model.SupportHeightMm > 0f, $"277 支持面の高さが正ではありません: {model.ModelKey}");
                Require(model.HasCandle == candleKeys.Contains(model.ModelKey),
                    $"277 ティーライト表示が炉の種別と一致しません: {model.ModelKey}");
            }
            onJudgmentLine?.Invoke("PASS 277 全14モデルとティーライトの読み込み・支持高・表示フラグ");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var state = new WaxProductState { MoneyYen = 100_000 };
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var transactions = new WaxProductTransactions(state, save);
                foreach (var furnace in targetFurnaces)
                {
                    var model = WaxFurnaceModelCatalog.Find(furnace.ModelKey);
                    Require(model != null, $"277 モデルが未登録です: {furnace.ModelKey}");
                    if (!furnace.IsDefaultOwned)
                        Require(WaxFurnacePurchase.TryBuyFurnace(state, transactions, state.NextTransactionId++, furnace.FurnaceId),
                            $"277 購入できません: {furnace.FurnaceId}");
                    Require(WaxFurnaceCatalog.IsOwned(state, furnace.FurnaceId) &&
                        WaxFurnacePurchase.TryEquipFurnace(state, transactions, state.NextTransactionId++, furnace.FurnaceId) &&
                        WaxFurnaceCatalog.EquippedDefinition(state) == furnace &&
                        WaxFurnaceModelCatalog.EquippedModel(state) == model,
                        $"277 所持・装備・モデル解決に失敗しました: {furnace.FurnaceId}");
                }
                onJudgmentLine?.Invoke("PASS 277 全14炉の ModelKey・所持・装備・EquippedModel");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
            yield return null;
        }

        internal static IEnumerable<object> RunElectricFurnaces(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("電気炉3点（005・011・017）の登録・装備・支持高", 0f) == true) yield break;

            Require(WaxFurnaceCatalog.All.Count == 17 && WaxFurnaceModelCatalog.All.Count == 17 &&
                WaxFurnaceCatalog.ElectricTrial284.Count == 3 && WaxFurnaceModelCatalog.ElectricTrial284.Count == 3,
                "284 炉とモデルの全体件数（17件）または追加分（3件）が一致しません。");

            var expected = new[]
            {
                (furnaceId: "direct-melt-pot", modelKey: "pkg60-005", supportMm: 70f,
                    offsetMm: new Vector3(0f, 0f, -4f), yawDeg: 180f),
                (furnaceId: "spoon-heater-dock", modelKey: "pkg60-011", supportMm: 22.8f,
                    offsetMm: new Vector3(3f, 0f, 0f), yawDeg: 180f),
                (furnaceId: "flat-spoon-hotplate", modelKey: "pkg60-017", supportMm: 22f,
                    offsetMm: Vector3.zero, yawDeg: 90f),
            };
            float expectedBubbleChance = WaxFluidSimulation.BubbleGateBaseChance * WaxFluidSimulation.ElectricFurnaceBubbleRateFactor;
            float restBottomY = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonRestHeight;
            var motion = new WaxSpoonStationMotion();
            Require(motion.Start(WaxSpoonStation.Furnace), "284 炉ステーションへの移動を開始できません。");
            motion.Advance(WaxSpoonStationMotion.Duration);

            foreach (var item in expected)
            {
                var furnace = WaxFurnaceCatalog.Find(item.furnaceId);
                var model = WaxFurnaceModelCatalog.Find(item.modelKey);
                Require(furnace != null && model != null &&
                    furnace.ModelKey == item.modelKey &&
                    WaxFurnaceModelCatalog.ForFurnace(furnace) == model &&
                    furnace.PriceYen == 1_500 && !furnace.IsDefaultOwned,
                    $"284 電気炉の登録定義が不正です: {item.furnaceId}");
                if (item.furnaceId == "direct-melt-pot")
                {
                    Require(furnace.DisplayName.Contains("開発中", StringComparison.Ordinal) &&
                        furnace.DisplayName.Contains("仮", StringComparison.Ordinal),
                        "284 005 の表示名に開発中・仮扱いの表記がありません。");
                }

                var prefab = Resources.Load<GameObject>(model.ResourcePath);
                Require(prefab != null &&
                    AssetDatabase.GetAssetPath(prefab) == $"Assets/WaxFluidPrototype/Resources/{model.ResourcePath}.glb" &&
                    prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh != null,
                    $"284 GLB を読み込めません: {model.ResourcePath}");
                Require(!model.HasCandle && model.FurnaceKind == WaxFurnace.Electric &&
                    Mathf.Approximately(WaxBubbleGate.EffectiveProbability(model.FurnaceKind, false), expectedBubbleChance),
                    $"284 電気炉区分または気泡補正が一致しません: {item.modelKey}");
                Require(Mathf.Approximately(model.SupportHeightMm, item.supportMm) &&
                    model.ModelOffsetMm == item.offsetMm &&
                    Mathf.Approximately(model.ModelYawDegrees, item.yawDeg),
                    $"284 支持高または配置パラメータが根拠値と一致しません: {item.modelKey}");

                motion.SetFurnaceSupportHeight(model);
                float effectiveSupportMm = item.supportMm * WaxFurnaceModelCatalog.DisplayScale;
                Vector3 expectedOffset = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(effectiveSupportMm);
                Require(motion.Offset == expectedOffset &&
                    Mathf.Approximately(motion.Offset.y + restBottomY, WaxWorkbenchStage.DeskTopY + effectiveSupportMm),
                    $"284 ステーション高さが実効支持高（基礎×0.75）と一致しません: {item.modelKey}");
            }
            onJudgmentLine?.Invoke("PASS 284 005・011・017 のカタログ登録・GLB解決・電気炉区分・支持高・配置");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 10_000 };
                var transactions = new WaxProductTransactions(state, save);
                foreach (var item in expected)
                {
                    var furnace = WaxFurnaceCatalog.Find(item.furnaceId);
                    var model = WaxFurnaceModelCatalog.Find(item.modelKey);
                    Require(WaxFurnacePurchase.TryBuyFurnace(state, transactions, state.NextTransactionId++, item.furnaceId) &&
                        WaxFurnaceCatalog.IsOwned(state, item.furnaceId) &&
                        WaxFurnacePurchase.TryEquipFurnace(state, transactions, state.NextTransactionId++, item.furnaceId) &&
                        WaxFurnaceCatalog.EquippedDefinition(state) == furnace &&
                        WaxFurnaceModelCatalog.EquippedModel(state) == model,
                        $"284 購入または装備切り替えに失敗しました: {item.furnaceId}");

                    var loaded = save.Load();
                    Require(loaded.EquippedFurnaceId == item.furnaceId &&
                        WaxFurnaceCatalog.IsOwned(loaded, item.furnaceId) &&
                        WaxFurnaceCatalog.EquippedDefinition(loaded) == furnace &&
                        WaxFurnaceModelCatalog.EquippedModel(loaded) == model,
                        $"284 保存・再読込後の装備復元が一致しません: {item.furnaceId}");
                }

                Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, state.NextTransactionId++, WaxFurnaceCatalog.DefaultFurnaceId) &&
                    save.Load().EquippedFurnaceId == WaxFurnaceCatalog.DefaultFurnaceId,
                    "284 標準炉へ戻した後の保存・再読込に失敗しました。");
                var last = expected[^1];
                Require(WaxFurnacePurchase.TryEquipFurnace(state, transactions, state.NextTransactionId++, last.furnaceId) &&
                    WaxFurnaceModelCatalog.EquippedModel(save.Load()).ModelKey == last.modelKey,
                    "284 標準炉から電気炉への再装備・再読込に失敗しました。");
                onJudgmentLine?.Invoke("PASS 284 005・011・017 の購入・装備切り替え・保存・再読込");
            }
            finally
            {
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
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
            Require(Mathf.Approximately(WaxFurnaceModelCatalog.ModelScale, 1000f),
                "246c ModelScale が 1000f ではありません。");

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
            motion.SetFurnaceSupportHeight(wooden);
            float expectedWoodenMm = 37.6f * WaxFurnaceModelCatalog.DisplayScale;
            Require(Mathf.Approximately(expectedWoodenMm, 28.2f),
                "246c wooden-standard の実効支持面高さが 28.2mm ではありません。");
            Vector3 expectedWooden = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(expectedWoodenMm);
            Require(motion.FurnaceOffset == expectedWooden &&
                Mathf.Approximately(motion.FurnaceOffset.y + restBottomY, WaxWorkbenchStage.DeskTopY + expectedWoodenMm),
                "246c wooden-standard のステーション高さが実効支持面 28.2mm に一致しません。");

            Require(motion.Start(WaxSpoonStation.Furnace), "246c 炉ステーションへの移動を開始できません。");
            motion.Advance(WaxSpoonStationMotion.Duration);
            Require(!motion.IsMoving && motion.Offset == expectedWooden,
                "246c 到着後のスプーン位置が wooden-standard の実効支持面高さに一致しません。");

            float expectedAstralMm = 80.0f * WaxFurnaceModelCatalog.DisplayScale;
            Require(Mathf.Approximately(expectedAstralMm, 60.0f),
                "246c astral の実効支持面高さが 60.0mm ではありません。");
            Vector3 expectedAstral = WaxWorkbenchStage.FurnaceSpoonOffsetForSupportHeight(expectedAstralMm);
            Require(motion.SetFurnaceSupportHeight(astral) &&
                motion.Offset == expectedAstral &&
                Mathf.Approximately(motion.Offset.y + restBottomY, WaxWorkbenchStage.DeskTopY + expectedAstralMm),
                "246c 炉切替後にスプーン高さが astral の実効支持面 60.0mm に追随しません。");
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

            // 246c の4ファイル照合は従来の炉とティーライトが対象。試験導入分は277で読み込む。
            var trialFiles = WaxFurnaceModelCatalog.Trial.Select(model =>
                Path.Combine(furnaceDir, Path.GetFileName(model.ResourcePath) + ".glb"));
            var expectedResources = new HashSet<string>(StringComparer.Ordinal);
            foreach (var model in WaxFurnaceModelCatalog.All.Except(WaxFurnaceModelCatalog.Trial))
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

            string[] actualFiles = Directory.GetFiles(furnaceDir, "*.glb").Except(trialFiles).ToArray();
            Require(actualFiles.Length == 4,
                $"246c FurnaceModels 配下の .glb 件数が 4 件ではありません: {actualFiles.Length}");
            var actualResources = new HashSet<string>(StringComparer.Ordinal);
            foreach (string file in actualFiles)
                actualResources.Add("FurnaceModels/" + Path.GetFileNameWithoutExtension(file));

            Require(actualResources.SetEquals(expectedResources),
                "246c カタログの Resources パス集合が FurnaceModels 配下の4ファイルと一致しません。");
        }

        internal static IEnumerable<object> RunFurnaceScale(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("炉モデルのスケール（1000）・当初3炉のGLB高さと支持高・仮炉フォールバック", 0f) == true)
                yield break;

            Require(Mathf.Approximately(WaxFurnaceModelCatalog.ModelScale, 1000f),
                "291 ModelScale が 1000f ではありません。");

            var originalIds = new[] { "wooden-standard", "quiet-kiln", "astral" };
            foreach (string furnaceId in originalIds)
            {
                var furnace = WaxFurnaceCatalog.Find(furnaceId);
                Require(furnace != null, $"291 炉定義が見つかりません: {furnaceId}");
                var model = WaxFurnaceModelCatalog.ForFurnace(furnace);
                var prefab = Resources.Load<GameObject>(model.ResourcePath);
                Require(prefab != null, $"291 GLB を読み込めません: {model.ResourcePath}");
                float heightMeters = MeasurePrefabHeightMeters(prefab);
                float scaledHeightMm = heightMeters * WaxFurnaceModelCatalog.ModelScale;
                float diffMm = Mathf.Abs(scaledHeightMm - model.SupportHeightMm);
                Require(diffMm <= 2f,
                    $"291 {furnaceId} の GLB 高さ×{WaxFurnaceModelCatalog.ModelScale} ({scaledHeightMm:F2}mm) が支持面高さ ({model.SupportHeightMm:F2}mm) と ±2mm 以内で一致しません (差={diffMm:F2}mm)。");
            }
            onJudgmentLine?.Invoke("PASS 291 ModelScale（1000）と当初3炉（wooden-standard / quiet-kiln / astral）の GLB 高さ ×1000 が支持面高さと ±2mm 以内で一致");
            yield return null;

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "291 検証用のシェーダーが見つかりません。");

            var parent = new GameObject("291 furnace check");
            try
            {
                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                Vector3 expectedScale = Vector3.one * WaxFurnaceModelCatalog.EffectiveModelScale;
                Require(stage.FurnaceModelWrapperLocalScale == expectedScale &&
                    stage.CandleModelWrapperLocalScale == expectedScale,
                    "291 炉ラッパーまたはキャンドルラッパーの localScale が EffectiveModelScale（750）と一致しません。");

                stage.ApplyFurnaceModel(WaxFurnaceModelCatalog.Default);
                Require(stage.HasLoadedFurnaceModel && !stage.ShowsPlaceholderFurnace,
                    "291 正常な炉モデルの適用後に仮炉が非表示になっていません。");

                var broken = new WaxFurnaceModelDefinition
                {
                    ModelKey = "broken-291",
                    ResourcePath = "FurnaceModels/missing_furnace_291",
                    SupportHeightMm = 37.6f,
                    HasCandle = false,
                };
                stage.ApplyFurnaceModel(broken);
                Require(!stage.HasLoadedFurnaceModel && stage.ShowsPlaceholderFurnace,
                    "291 GLB 読み込み失敗時に仮炉が再表示されていません。");

                stage.ApplyFurnaceModel(WaxFurnaceModelCatalog.Default);
                Require(stage.HasLoadedFurnaceModel && !stage.ShowsPlaceholderFurnace,
                    "291 正常な炉モデルへ戻した後に仮炉が非表示になっていません。");
                onJudgmentLine?.Invoke("PASS 291 炉ラッパー localScale（実効 750 = 1000×0.75）と GLB 失敗時の仮炉再表示フォールバック");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        private static float MeasurePrefabHeightMeters(GameObject prefab)
        {
            Matrix4x4 worldToRoot = prefab.transform.worldToLocalMatrix;
            float minY = float.PositiveInfinity;
            float maxY = float.NegativeInfinity;
            int meshCount = 0;
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(includeInactive: true))
            {
                if (filter.sharedMesh == null) continue;
                meshCount++;
                Matrix4x4 toRoot = worldToRoot * filter.transform.localToWorldMatrix;
                Bounds bounds = filter.sharedMesh.bounds;
                Vector3 min = bounds.min;
                Vector3 max = bounds.max;
                for (int ix = 0; ix <= 1; ix++)
                {
                    float x = ix == 0 ? min.x : max.x;
                    for (int iy = 0; iy <= 1; iy++)
                    {
                        float y = iy == 0 ? min.y : max.y;
                        for (int iz = 0; iz <= 1; iz++)
                        {
                            float z = iz == 0 ? min.z : max.z;
                            float transformedY = toRoot.MultiplyPoint3x4(new Vector3(x, y, z)).y;
                            if (transformedY < minY) minY = transformedY;
                            if (transformedY > maxY) maxY = transformedY;
                        }
                    }
                }
            }
            Require(meshCount > 0, $"291 プレハブ内にメッシュがありません: {prefab.name}");
            return maxY - minY;
        }

        internal static IEnumerable<object> RunDisplayScale(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("炉モデルの表示倍率（0.75）・実効スケール（750）・支持高スケール", 0f) == true)
                yield break;

            // 1. 表示倍率定数の単一定義（値 0.75f）と実効スケール（750 = 1000 * 0.75）。
            Require(Mathf.Approximately(WaxFurnaceModelCatalog.ModelScale, 1000f) &&
                Mathf.Approximately(WaxFurnaceModelCatalog.DisplayScale, 0.75f) &&
                Mathf.Approximately(WaxFurnaceModelCatalog.EffectiveModelScale, 750f) &&
                Mathf.Approximately(WaxFurnaceModelCatalog.EffectiveModelScale,
                    WaxFurnaceModelCatalog.ModelScale * WaxFurnaceModelCatalog.DisplayScale),
                "295 ModelScale（1000）・DisplayScale（0.75）・EffectiveModelScale（750）の関係が不正です。");

            var furnaceTypes = new[]
            {
                typeof(WaxFurnaceModelCatalog),
                typeof(WaxFurnaceModelDefinition),
                typeof(WaxFurnaceCatalog),
                typeof(WaxWorkbenchStage),
                typeof(WaxSpoonStationMotion),
            };
            var displayScaleFields = new List<FieldInfo>();
            const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
            foreach (var type in furnaceTypes)
            {
                foreach (var field in type.GetFields(flags))
                {
                    if (field.Name == "DisplayScale")
                        displayScaleFields.Add(field);
                }
            }
            Require(displayScaleFields.Count == 1 &&
                displayScaleFields[0].DeclaringType == typeof(WaxFurnaceModelCatalog) &&
                displayScaleFields[0].IsLiteral &&
                !displayScaleFields[0].IsInitOnly &&
                displayScaleFields[0].IsAssembly &&
                displayScaleFields[0].FieldType == typeof(float) &&
                displayScaleFields[0].GetRawConstantValue() is float rawValue &&
                Mathf.Approximately(rawValue, 0.75f),
                $"295 DisplayScale 定数が単一箇所（WaxFurnaceModelCatalog, internal const float = 0.75f）に定義されていません（検出件数={displayScaleFields.Count}）。");
            onJudgmentLine?.Invoke("PASS 295 表示倍率定数 DisplayScale（0.75f）が WaxFurnaceModelCatalog に単一定義");

            // 2. 全カタログ炉の実効モデルスケール 750（=1000×0.75）とオフセット追随。
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "295 検証用のシェーダーが見つかりません。");
            Vector3 expectedScale = Vector3.one * 750f;
            var parent = new GameObject("295 furnace display scale check");
            try
            {
                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                Require(stage.FurnaceModelWrapperLocalScale == expectedScale &&
                    stage.CandleModelWrapperLocalScale == expectedScale,
                    "295 初期状態の炉ラッパーまたはキャンドルラッパーの localScale が 750 ではありません。");

                int total = WaxFurnaceModelCatalog.All.Count;
                for (int i = 0; i < total; i++)
                {
                    var model = WaxFurnaceModelCatalog.All[i];
                    if (reportProgress?.Invoke($"炉モデル表示倍率確認 ({model.ModelKey})", (float)i / total) == true)
                        yield break;

                    stage.ApplyFurnaceModel(model);
                    Require(stage.HasLoadedFurnaceModel && !stage.ShowsPlaceholderFurnace,
                        $"295 炉モデルを読み込めません: {model.ModelKey}");
                    Require(stage.FurnaceModelWrapperLocalScale == expectedScale &&
                        Vector3.Distance(stage.LoadedFurnaceLossyScale, expectedScale) <= 1e-2f,
                        $"295 {model.ModelKey} の実効モデルスケールが 750 ではありません (wrapper={stage.FurnaceModelWrapperLocalScale}, loaded={stage.LoadedFurnaceLossyScale})。");
                    Require(Vector3.Distance(stage.FurnaceModelWrapperLocalPosition, model.ModelOffsetMm * 0.75f) <= 1e-3f,
                        $"295 {model.ModelKey} の炉モデルオフセットが 0.75 倍になっていません。");

                    if (model.HasCandle)
                    {
                        Require(stage.CandleModelWrapperLocalScale == expectedScale &&
                            Vector3.Distance(stage.LoadedCandleLossyScale, expectedScale) <= 1e-2f,
                            $"295 {model.ModelKey} のキャンドル実効スケールが 750 ではありません (wrapper={stage.CandleModelWrapperLocalScale}, loaded={stage.LoadedCandleLossyScale})。");
                        Require(Vector3.Distance(stage.CandleModelWrapperLocalPosition, model.CandleOffsetMm * 0.75f) <= 1e-3f,
                            $"295 {model.ModelKey} のキャンドルオフセットが 0.75 倍になっていません。");
                    }
                    yield return null;
                }
                onJudgmentLine?.Invoke($"PASS 295 全{total}炉の実効モデルスケール 750（=1000×0.75）とオフセット追随");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }

            // 3. 全カタログ炉の使用支持高さが基礎値 ×0.75（原作3点の 28.2 / 28.2 / 60.0 を含む）。
            float restBottomY = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonRestHeight;
            var motion = new WaxSpoonStationMotion();
            Require(motion.Start(WaxSpoonStation.Furnace), "295 炉ステーションへの移動を開始できません。");
            motion.Advance(WaxSpoonStationMotion.Duration);

            foreach (var model in WaxFurnaceModelCatalog.All)
            {
                float expectedSupportMm = model.SupportHeightMm * 0.75f;
                float effectiveMm = WaxFurnaceModelCatalog.EffectiveSupportHeightMm(model);
                Require(Mathf.Abs(effectiveMm - expectedSupportMm) <= 1e-3f,
                    $"295 {model.ModelKey} の EffectiveSupportHeightMm ({effectiveMm:F4}mm) が基礎値×0.75 ({expectedSupportMm:F4}mm) と一致しません。");

                motion.SetFurnaceSupportHeight(model);
                float appliedSupportMm = motion.Offset.y + restBottomY - WaxWorkbenchStage.DeskTopY;
                Require(Mathf.Abs(appliedSupportMm - expectedSupportMm) <= 1e-3f,
                    $"295 {model.ModelKey} のステーション支持高さ ({appliedSupportMm:F4}mm) が基礎値×0.75 ({expectedSupportMm:F4}mm) と一致しません。");
            }

            var originalChecks = new[]
            {
                (furnaceId: "wooden-standard", baseMm: 37.6f, expectedEffectiveMm: 28.2f),
                (furnaceId: "quiet-kiln", baseMm: 37.6f, expectedEffectiveMm: 28.2f),
                (furnaceId: "astral", baseMm: 80.0f, expectedEffectiveMm: 60.0f),
            };
            foreach (var item in originalChecks)
            {
                var model = WaxFurnaceModelCatalog.ForFurnace(WaxFurnaceCatalog.Find(item.furnaceId));
                float effectiveMm = WaxFurnaceModelCatalog.EffectiveSupportHeightMm(model);
                motion.SetFurnaceSupportHeight(model);
                float appliedSupportMm = motion.Offset.y + restBottomY - WaxWorkbenchStage.DeskTopY;
                Require(Mathf.Approximately(model.SupportHeightMm, item.baseMm) &&
                    Mathf.Abs(effectiveMm - item.expectedEffectiveMm) <= 1e-3f &&
                    Mathf.Abs(appliedSupportMm - item.expectedEffectiveMm) <= 1e-3f,
                    $"295 原作炉 {item.furnaceId} の支持高さが 基礎={item.baseMm:F1}mm / 実効={item.expectedEffectiveMm:F1}mm に一致しません (actual={appliedSupportMm:F4}mm)。");
            }
            onJudgmentLine?.Invoke($"PASS 295 全{WaxFurnaceModelCatalog.All.Count}炉の支持高さが基礎値×0.75（原作3炉: 28.2 / 28.2 / 60.0 mm）");
        }
    }
}
#endif
