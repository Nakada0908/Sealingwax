#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxOutlineFormingChecks
    {
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const float Gap = WaxFluidSimulation.RimPressGap;
        // 楕円ステップ専用の押し切り深さ（実プレイ既定 1.1mm）。
        // 293 と同様、円形用の 1.8mm ではなく実プレイ条件で測定する（項目305/308）。
        private const float OvalPressGap = 1.1f;
        private const float Raised = WaxFluidDemo.RaisedStampHeight;
        private const float CameraY = 50f;
        private const float ViewHalfHeight = 22f;
        private const int AzimuthSamples = WaxHeadOutline.SampleCount;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("無地形状ヘッド3点の輪郭とカタログ検証", 0f) == true) yield break;
            CheckCatalogAndOutlines();
            CheckPatternOutlineDerivation();
            onJudgmentLine?.Invoke("PASS 282 無地形状ヘッド3点の輪郭定義・カタログ・GLB・購入/装備・柄ヘッド輪郭導出");
            yield return null;

            if (reportProgress?.Invoke("円形ヘッドと楕円ヘッドの押印輪郭比較", 0.35f) == true) yield break;
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "282 流体ソルバーが見つかりません。");
            var host = new GameObject("282 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
            ComputeShader solver = null;
            WaxStampHead circleGenerated = null;
            WaxStampHead ovalGenerated = null;
            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();
                var request = WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "282 URP の描画リクエストに対応していません。");

                var circleHead = WaxStampHead.LoadSnowflake(out circleGenerated);
                Require(circleHead.Outline.IsCircle, "282 既定の雪の結晶ヘッドが円形判定ではありません。");
                for (int i = 0; i < AzimuthSamples; i++)
                    Require(Mathf.Approximately(circleHead.Outline[i], WaxFluidSimulation.StampRadius),
                        $"282 円形ヘッドの r(θ) が一定ではありません: [{i}]={circleHead.Outline[i]}");

                using var fluid = new WaxFluidSimulation(WaxParticleResolution.Standard);
                fluid.Initialize(solver);
                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();

                // 1) 円形ヘッド押印・成形
                fluid.SetStampMode(WaxStampMode.Product, circleHead);
                WaxPatternFormingChecks.PrepareFormingPile(fluid);
                fluid.ReadPressStart(0f, 0f);
                float circleHeight = Raised;
                for (int steps = 0; circleHeight > Gap && steps < WaxPatternFormingChecks.MaxPressSteps; steps++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(circleHeight, Gap, WaxFluidDemo.DefaultPressSpeed);
                    circleHeight = fluid.Step(true, Mathf.MoveTowards(circleHeight, Gap, speed * Step), 0f);
                    if (steps % 8 == 7 && circleHeight > Gap) yield return null;
                }
                fluid.EvaluateProductForming(Gap);
                Require(fluid.PatternFormingResult.HasValue && fluid.PatternFormingResult.Value.Formed,
                    $"282 円形ヘッドの成形に失敗しました: {fluid.PatternFormingResult}");
                Require(fluid.FormedStamp != null && fluid.FormedStamp.Outline.IsCircle
                    && Mathf.Approximately(fluid.FormedStamp.Plane.w, WaxFluidSimulation.StampRadius),
                    "282 円形ヘッドの FormedStamp が従来の円形仕様と一致しません。");
                density.SetPressedSurface(circleHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                var circleDepth = WaxImprintChecks.ReadImprintDepth(camera, request, density, "282", out int circleSize);
                Require(density.ReadFormingVolumeBalance().HasValue, "282 円形ヘッドの体積差バランスを取得できません。");
                var circleStats = MeasurePoolRadii(circleDepth, circleSize);
                Require(circleStats.validCount == AzimuthSamples,
                    $"282 円形ヘッドの有効方位数が不足しています: {circleStats.validCount}/{AzimuthSamples}");
                onJudgmentLine?.Invoke(FormattableString.Invariant(
                    $"PASS 282 円形ヘッド r(θ)=12.5mm一定・従来成形一致 (平均={circleStats.mean:F2}mm std={circleStats.std:F2}mm range={circleStats.range:F2}mm)"));

                if (reportProgress?.Invoke("楕円ヘッド（blank-004）の押印輪郭検証", 0.70f) == true) yield break;

                // 2) 無地楕円ヘッド押印・成形
                var ovalDef = WaxHeadCatalog.Find("blank-004");
                var ovalHead = WaxHeadPatternLoader.LoadHead(ovalDef, out ovalGenerated);
                Require(ovalHead != null && !ovalHead.Outline.IsCircle && ovalHead.MaximumDepth == 0f,
                    "282 楕円ヘッド（blank-004）の無地ヘッド読み込みに失敗しました。");

                fluid.SetStampMode(WaxStampMode.Product, ovalHead);
                WaxPatternFormingChecks.PrepareFormingPile(fluid);
                fluid.ReadPressStart(0f, 0f);
                float ovalHeight = Raised;
                for (int steps = 0; ovalHeight > OvalPressGap && steps < WaxPatternFormingChecks.MaxPressSteps; steps++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(ovalHeight, OvalPressGap, WaxFluidDemo.DefaultPressSpeed);
                    ovalHeight = fluid.Step(true, Mathf.MoveTowards(ovalHeight, OvalPressGap, speed * Step), 0f);
                    if (steps % 8 == 7 && ovalHeight > OvalPressGap) yield return null;
                }
                fluid.EvaluateProductForming(OvalPressGap);
                Require(fluid.FormedStamp != null && !fluid.FormedStamp.Outline.IsCircle,
                    "282 楕円ヘッドの FormedStamp が非円形になっていません。");
                density.SetPressedSurface(ovalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                var ovalDepth = WaxImprintChecks.ReadImprintDepth(camera, request, density, "282", out int ovalSize);
                var ovalStats = MeasurePoolRadii(ovalDepth, ovalSize);
                Require(ovalStats.validCount == AzimuthSamples,
                    $"282 楕円ヘッドの有効方位数が不足しています: {ovalStats.validCount}/{AzimuthSamples}");
                Require(ovalStats.majorMean > ovalStats.minorMean + 1.0f,
                    FormattableString.Invariant($"282 楕円ヘッドの蝋プールが長軸方向に伸びていません: 長軸={ovalStats.majorMean:F2}mm 短軸={ovalStats.minorMean:F2}mm"));
                Require(ovalStats.std > circleStats.std && ovalStats.range >= 1.4f,
                    FormattableString.Invariant($"282 楕円ヘッドの輪郭半径ばらつきが円形を上回っていません: ovalStd={ovalStats.std:F2} circleStd={circleStats.std:F2} ovalRange={ovalStats.range:F2}"));
                onJudgmentLine?.Invoke(FormattableString.Invariant(
                    $"PASS 282 楕円ヘッド押印輪郭が形状に沿う (長軸={ovalStats.majorMean:F2}mm 短軸={ovalStats.minorMean:F2}mm std={ovalStats.std:F2}mm range={ovalStats.range:F2}mm)"));
            }
            finally
            {
                WaxStampHead.DestroyGenerated(circleGenerated);
                WaxStampHead.DestroyGenerated(ovalGenerated);
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void CheckCatalogAndOutlines()
        {
            Require(WaxHeadCatalog.Original.Count == 193, "282 WaxHeadCatalog.Original の件数が変わっています。");
            var specs = new[]
            {
                (id: "blank-004", modelPath: "HeadModels/blank_oval_head"),
                (id: "blank-010", modelPath: "HeadModels/blank_square_head"),
                (id: "blank-016", modelPath: "HeadModels/blank_hex_head"),
            };

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 2700 };
                var transactions = new WaxProductTransactions(state, save);

                foreach (var spec in specs)
                {
                    var head = WaxHeadCatalog.Find(spec.id);
                    Require(head != null && head.PriceYen == 900 && !head.IsDefaultOwned
                        && head.PatternResource == null && head.ModelKey == spec.id
                        && head.Outline != null && !head.Outline.IsCircle,
                        $"282 無地形状ヘッド定義が不正です: {spec.id}");

                    var model = WaxHeadModelCatalog.Find(head.ModelKey);
                    Require(model != null && model.ResourcePath == spec.modelPath,
                        $"282 モデルカタログ定義が不正です: {spec.id}");
                    var prefab = Resources.Load<GameObject>(model.ResourcePath);
                    Require(prefab != null
                        && AssetDatabase.GetAssetPath(prefab) == $"Assets/WaxFluidPrototype/Resources/{model.ResourcePath}.glb"
                        && prefab.GetComponentInChildren<MeshRenderer>() != null
                        && prefab.GetComponentInChildren<MeshFilter>()?.sharedMesh != null,
                        $"282 GLB を読み込めません: {model.ResourcePath}");

                    Require(WaxHeadPurchase.TryBuyHead(state, transactions, state.NextTransactionId++, spec.id)
                        && WaxHeadPurchase.TryEquipHead(state, transactions, state.NextTransactionId++, spec.id)
                        && WaxHeadModelCatalog.EquippedModel(state) == model,
                        $"282 購入・装備・モデル解決に失敗しました: {spec.id}");
                    var loaded = save.Load();
                    Require(WaxHeadModelCatalog.EquippedModel(loaded) == model,
                        $"282 セーブ復元後のモデル解決が不一致です: {spec.id}");

                    var preview = WaxHeadPreviewCache.BuildPreview(head);
                    var circleSwatch = WaxHeadPreviewData.BuildSwatch(head.DiameterMm);
                    Require(preview != null && preview.Length == WaxHeadPreviewData.PreviewSize * WaxHeadPreviewData.PreviewSize * 3
                        && !System.Linq.Enumerable.SequenceEqual(preview, circleSwatch),
                        $"282 プレビューが形状輪郭を反映していません: {spec.id}");

                    var stamp = WaxHeadPatternLoader.LoadHead(head, out var generated);
                    try
                    {
                        Require(stamp != null && WaxStampHeightfield.IsCompatible(stamp.Heightfield)
                            && stamp.MaximumDepth == 0f && stamp.Outline == head.Outline,
                            $"282 無地形状ヘッドの読み込みが不正です: {spec.id}");
                    }
                    finally
                    {
                        WaxStampHead.DestroyGenerated(generated);
                    }
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }

            // 楕円ヘッド（29.0 × 21.5 mm → 長半軸 14.5 mm、短半軸 10.75 mm）
            var oval = WaxHeadCatalog.Find("blank-004").Outline;
            Require(Mathf.Abs(oval.SampleAngle(0f) - 14.5f) <= 0.05f
                && Mathf.Abs(oval.SampleAngle(Mathf.PI) - 14.5f) <= 0.05f
                && Mathf.Abs(oval.SampleAngle(Mathf.PI * 0.5f) - 10.75f) <= 0.05f
                && Mathf.Abs(oval.SampleAngle(Mathf.PI * 1.5f) - 10.75f) <= 0.05f
                && oval.MaxRadius > oval.MinRadius + 3.0f,
                $"282 楕円 r(θ) が期待値と不一致です: min={oval.MinRadius:F3} max={oval.MaxRadius:F3}");

            // 四角ヘッド（20.0 mm、角丸 R0.7 mm → 辺中央 10.0 mm、角 13.852 mm）
            var square = WaxHeadCatalog.Find("blank-010").Outline;
            Require(Mathf.Abs(square.SampleAngle(0f) - 10.0f) <= 0.05f
                && Mathf.Abs(square.SampleAngle(Mathf.PI * 0.5f) - 10.0f) <= 0.05f
                && Mathf.Abs(square.SampleAngle(Mathf.PI * 0.25f) - 13.852f) <= 0.1f
                && Mathf.Abs(square.SampleAngle(Mathf.PI * 0.75f) - 13.852f) <= 0.1f,
                $"282 四角 r(θ) が期待値と不一致です: min={square.MinRadius:F3} max={square.MaxRadius:F3}");

            // 六角ヘッド（対辺 23.0 mm → 頂点 13.279 mm、辺中央 11.5 mm）
            var hex = WaxHeadCatalog.Find("blank-016").Outline;
            Require(Mathf.Abs(hex.SampleAngle(0f) - 13.279f) <= 0.05f
                && Mathf.Abs(hex.SampleAngle(Mathf.PI / 3f) - 13.279f) <= 0.1f
                && Mathf.Abs(hex.SampleAngle(Mathf.PI / 6f) - 11.5f) <= 0.1f
                && Mathf.Abs(hex.SampleAngle(Mathf.PI * 0.5f) - 11.5f) <= 0.1f,
                $"282 六角 r(θ) が期待値と不一致です: min={hex.MinRadius:F3} max={hex.MaxRadius:F3}");
        }

        private static void CheckPatternOutlineDerivation()
        {
            foreach (var circularId in new[] { "model-029", "pattern-tabibito-no-rashinban" })
            {
                var head = WaxHeadCatalog.Find(circularId);
                var stamp = WaxHeadPatternLoader.LoadPatternHead(head, out var generated);
                try
                {
                    Require(stamp != null && stamp.Outline.IsCircle
                        && Mathf.Approximately(stamp.Outline.MinRadius, WaxStampHeightfield.Radius)
                        && Mathf.Approximately(stamp.Outline.MaxRadius, WaxStampHeightfield.Radius),
                        $"282 円形柄ヘッドが円として扱われません: {circularId}");
                }
                finally
                {
                    WaxStampHead.DestroyGenerated(generated);
                }
            }

            var shapedHead = WaxHeadCatalog.Find("pattern-goben-no-ume");
            var shapedStamp = WaxHeadPatternLoader.LoadPatternHead(shapedHead, out var shapedGenerated);
            try
            {
                // 287 仕様変更により柄ヘッドは円輪郭で読み込まれるため、将来のシルエット型ヘッド用の導出ヘルパ単体を検証する。
                Require(shapedStamp != null, $"282 非円形柄ヘッドの読み込みに失敗しました: pattern-goben-no-ume");
                var derivedOutline = WaxHeadOutline.FromHeightfield(shapedStamp.Heightfield, shapedHead.RadiusMm);
                Require(!derivedOutline.IsCircle
                    && derivedOutline.MaxRadius > derivedOutline.MinRadius + 0.5f,
                    $"282 非円形柄ヘッドの輪郭導出が期待どおりではありません: pattern-goben-no-ume min={derivedOutline.MinRadius:F3} max={derivedOutline.MaxRadius:F3}");
            }
            finally
            {
                WaxStampHead.DestroyGenerated(shapedGenerated);
            }
        }

        internal static IEnumerable<object> RunOutlineScope(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("輪郭適用範囲のカタログ・ローダー検証", 0f) == true) yield break;
            CheckOutlineScopeCatalog();
            onJudgmentLine?.Invoke("PASS 287 カタログ輪郭適用範囲（柄ヘッド全193点は円・非円形は無地形状3点のみ・明示輪郭定義に対応）");
            yield return null;

            if (reportProgress?.Invoke("非円形柄ヘッド・円形ヘッド・無地楕円ヘッドの実押印比較", 0.30f) == true) yield break;
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "287 流体ソルバーが見つかりません。");
            var host = new GameObject("287 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(1024, 1024, 24, RenderTextureFormat.ARGB32);
            ComputeShader solver = null;
            WaxStampHead umeGenerated = null;
            WaxStampHead circleGenerated = null;
            WaxStampHead ovalGenerated = null;
            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                var camera = host.GetComponent<Camera>();
                var request = WaxImprintChecks.ConfigureImprintCamera(camera, target, ViewHalfHeight, CameraY);
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "287 URP の描画リクエストに対応していません。");

                using var fluid = new WaxFluidSimulation(WaxParticleResolution.Standard);
                fluid.Initialize(solver);
                using var density = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true, FormedStampBlendOverride = 1f };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();
                var picker = new WaxFreehandSurfacePicker();

                // (a) 非円形柄ヘッド（pattern-goben-no-ume）→ 円輪郭のまま成形・ペン着色も円基準
                var umeDef = WaxHeadCatalog.Find("pattern-goben-no-ume");
                var umeHead = WaxHeadPatternLoader.LoadHead(umeDef, out umeGenerated);
                Require(umeHead != null && umeHead.Outline.IsCircle && umeHead.MaximumDepth > 0f,
                    "287 非円形柄ヘッド（pattern-goben-no-ume）が円輪郭で読み込まれませんでした。");

                fluid.SetStampMode(WaxStampMode.Product, umeHead);
                Require(fluid.ActiveStampOutline.IsCircle,
                    "287 非円形柄ヘッド設定後の ActiveStampOutline が円形判定ではありません。");
                WaxPatternFormingChecks.PrepareFormingPile(fluid);
                fluid.ReadPressStart(0f, 0f);
                float umeHeight = Raised;
                for (int steps = 0; umeHeight > Gap && steps < WaxPatternFormingChecks.MaxPressSteps; steps++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(umeHeight, Gap, WaxFluidDemo.DefaultPressSpeed);
                    umeHeight = fluid.Step(true, Mathf.MoveTowards(umeHeight, Gap, speed * Step), 0f);
                    if (steps % 8 == 7 && umeHeight > Gap) yield return null;
                }
                fluid.EvaluateProductForming(Gap);
                Require(fluid.PatternFormingResult.HasValue && fluid.PatternFormingResult.Value.Formed,
                    $"287 非円形柄ヘッドの成形に失敗しました: {fluid.PatternFormingResult}");
                Require(fluid.FormedStamp != null && fluid.FormedStamp.Outline.IsCircle
                    && Mathf.Approximately(fluid.FormedStamp.Plane.w, WaxFluidSimulation.StampRadius),
                    "287 非円形柄ヘッドの FormedStamp が円形仕様と一致しません。");
                density.SetPressedSurface(umeHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                var umeDepth = WaxImprintChecks.ReadImprintDepth(camera, request, density, "287", out int umeSize);
                var umeStats = MeasurePoolRadii(umeDepth, umeSize);
                Require(umeStats.validCount == AzimuthSamples,
                    $"287 非円形柄ヘッドの有効方位数が不足しています: {umeStats.validCount}/{AzimuthSamples}");

                picker.Build(fluid, Vector2.zero, umeHeight, WaxFluidDemo.VisualRadius, umeHead.Heightfield, 0f);
                WaxPenOutlineChecks.AssertMatchesConstantRadiusReference(picker, fluid, Vector2.zero, umeHeight,
                    WaxFluidDemo.VisualRadius, umeHead.Heightfield, 0f, "287 非円形柄ヘッド（五弁の梅）実押印", requireGrooves: false);
                onJudgmentLine?.Invoke(FormattableString.Invariant(
                    $"PASS 287 非円形柄ヘッド（五弁の梅）の成形輪郭とペン着色マスクが円基準一致 (平均={umeStats.mean:F2}mm std={umeStats.std:F2}mm range={umeStats.range:F2}mm)"));

                if (reportProgress?.Invoke("円形ヘッド（雪の結晶）の押印輪郭検証", 0.60f) == true) yield break;

                // (b) 円形ヘッド（雪の結晶）→ 従来と変わらず円輪郭で成形
                var circleHead = WaxStampHead.LoadSnowflake(out circleGenerated);
                Require(circleHead != null && circleHead.Outline.IsCircle,
                    "287 既定の雪の結晶ヘッドが円形判定ではありません。");
                fluid.SetStampMode(WaxStampMode.Product, circleHead);
                WaxPatternFormingChecks.PrepareFormingPile(fluid);
                fluid.ReadPressStart(0f, 0f);
                float circleHeight = Raised;
                for (int steps = 0; circleHeight > Gap && steps < WaxPatternFormingChecks.MaxPressSteps; steps++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(circleHeight, Gap, WaxFluidDemo.DefaultPressSpeed);
                    circleHeight = fluid.Step(true, Mathf.MoveTowards(circleHeight, Gap, speed * Step), 0f);
                    if (steps % 8 == 7 && circleHeight > Gap) yield return null;
                }
                fluid.EvaluateProductForming(Gap);
                Require(fluid.PatternFormingResult.HasValue && fluid.PatternFormingResult.Value.Formed,
                    $"287 円形ヘッドの成形に失敗しました: {fluid.PatternFormingResult}");
                Require(fluid.FormedStamp != null && fluid.FormedStamp.Outline.IsCircle
                    && Mathf.Approximately(fluid.FormedStamp.Plane.w, WaxFluidSimulation.StampRadius),
                    "287 円形ヘッドの FormedStamp が従来の円形仕様と一致しません。");
                density.SetPressedSurface(circleHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                var circleDepth = WaxImprintChecks.ReadImprintDepth(camera, request, density, "287", out int circleSize);
                var circleStats = MeasurePoolRadii(circleDepth, circleSize);
                Require(circleStats.validCount == AzimuthSamples,
                    $"287 円形ヘッドの有効方位数が不足しています: {circleStats.validCount}/{AzimuthSamples}");
                onJudgmentLine?.Invoke(FormattableString.Invariant(
                    $"PASS 287 円形ヘッドは従来どおり円輪郭で成形 (平均={circleStats.mean:F2}mm std={circleStats.std:F2}mm range={circleStats.range:F2}mm)"));

                if (reportProgress?.Invoke("無地形状ヘッド（blank-004 楕円）の押印輪郭検証", 0.80f) == true) yield break;

                // (c) 無地形状ヘッド（blank-004 楕円）→ 従来どおり形に沿って成形
                var ovalDef = WaxHeadCatalog.Find("blank-004");
                var ovalHead = WaxHeadPatternLoader.LoadHead(ovalDef, out ovalGenerated);
                Require(ovalHead != null && !ovalHead.Outline.IsCircle && ovalHead.MaximumDepth == 0f,
                    "287 楕円ヘッド（blank-004）の無地ヘッド読み込みに失敗しました。");
                fluid.SetStampMode(WaxStampMode.Product, ovalHead);
                WaxPatternFormingChecks.PrepareFormingPile(fluid);
                fluid.ReadPressStart(0f, 0f);
                float ovalHeight = Raised;
                for (int steps = 0; ovalHeight > OvalPressGap && steps < WaxPatternFormingChecks.MaxPressSteps; steps++)
                {
                    float speed = WaxFluidDemo.PressApproachSpeed(ovalHeight, OvalPressGap, WaxFluidDemo.DefaultPressSpeed);
                    ovalHeight = fluid.Step(true, Mathf.MoveTowards(ovalHeight, OvalPressGap, speed * Step), 0f);
                    if (steps % 8 == 7 && ovalHeight > OvalPressGap) yield return null;
                }
                fluid.EvaluateProductForming(OvalPressGap);
                Require(fluid.FormedStamp != null && !fluid.FormedStamp.Outline.IsCircle,
                    "287 楕円ヘッドの FormedStamp が非円形になっていません。");
                density.SetPressedSurface(ovalHeight, 0f, 0f, fluid.GrooveWidth, rimFade: 1f);
                var ovalDepth = WaxImprintChecks.ReadImprintDepth(camera, request, density, "287", out int ovalSize);
                var ovalStats = MeasurePoolRadii(ovalDepth, ovalSize);
                Require(ovalStats.validCount == AzimuthSamples,
                    $"287 楕円ヘッドの有効方位数が不足しています: {ovalStats.validCount}/{AzimuthSamples}");
                Require(ovalStats.majorMean > ovalStats.minorMean + 1.0f,
                    FormattableString.Invariant($"287 楕円ヘッドの蝋プールが長軸方向に伸びていません: 長軸={ovalStats.majorMean:F2}mm 短軸={ovalStats.minorMean:F2}mm"));
                Require(ovalStats.std > circleStats.std && ovalStats.std > umeStats.std
                    && ovalStats.range >= 1.4f && ovalStats.range > umeStats.range,
                    FormattableString.Invariant($"287 楕円ヘッドの輪郭ばらつきが円形/柄ヘッドを上回っていません: ovalStd={ovalStats.std:F2} circleStd={circleStats.std:F2} umeStd={umeStats.std:F2} ovalRange={ovalStats.range:F2} umeRange={umeStats.range:F2}"));
                onJudgmentLine?.Invoke(FormattableString.Invariant(
                    $"PASS 287 無地形状ヘッド（楕円）の押印輪郭が従来どおり形に沿う (長軸={ovalStats.majorMean:F2}mm 短軸={ovalStats.minorMean:F2}mm std={ovalStats.std:F2}mm range={ovalStats.range:F2}mm)"));
            }
            finally
            {
                WaxStampHead.DestroyGenerated(umeGenerated);
                WaxStampHead.DestroyGenerated(circleGenerated);
                WaxStampHead.DestroyGenerated(ovalGenerated);
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
                UnityEngine.Object.DestroyImmediate(host);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static void CheckOutlineScopeCatalog()
        {
            var expectedNonCircular = new HashSet<string> { "blank-004", "blank-010", "blank-016" };
            var actualNonCircular = new HashSet<string>();
            int patternCount = 0;

            foreach (var def in WaxHeadCatalog.All)
            {
                if (!string.IsNullOrEmpty(def.PatternResource))
                {
                    patternCount++;
                    Require(def.Outline == null,
                        $"287 柄ヘッドに明示的な Outline が設定されています: {def.HeadId}");
                }
                if (def.Outline != null && !def.Outline.IsCircle)
                {
                    actualNonCircular.Add(def.HeadId);
                }
            }

            Require(patternCount == 193,
                $"287 柄ヘッドの総数が193件ではありません（既存190＋モデル3）: {patternCount}");
            Require(actualNonCircular.SetEquals(expectedNonCircular),
                $"287 非円形輪郭を持つヘッドが無地形状3点のみではありません: {string.Join(", ", actualNonCircular)}");

            var patternSampleIds = new[]
            {
                "pattern-goben-no-ume",
                "pattern-hoshimachi-tsuki",
                "pattern-002",
                "pattern-006",
                "pattern-tabibito-no-rashinban",
                "model-029",
                "model-035",
                "model-047",
            };
            foreach (var id in patternSampleIds)
            {
                var def = WaxHeadCatalog.Find(id);
                Require(def != null, $"287 柄ヘッド定義が見つかりません: {id}");
                var stamp = WaxHeadPatternLoader.LoadHead(def, out var generated);
                try
                {
                    Require(stamp != null && stamp.MaximumDepth > 0f && stamp.Outline.IsCircle,
                        $"287 柄ヘッドが円輪郭で読み込まれませんでした: {id}");
                    for (int i = 0; i < AzimuthSamples; i++)
                    {
                        Require(Mathf.Approximately(stamp.Outline[i], def.RadiusMm),
                            $"287 柄ヘッドの r(θ) が半径一定ではありません: {id} [{i}]={stamp.Outline[i]} expected={def.RadiusMm}");
                    }
                    if (id == "pattern-goben-no-ume" || id == "pattern-hoshimachi-tsuki")
                    {
                        var derived = WaxHeadOutline.FromHeightfield(stamp.Heightfield, def.RadiusMm);
                        Require(!derived.IsCircle,
                            $"287 前提確認: {id} の柄支持領域が非円形と判定されませんでした。");
                    }
                }
                finally
                {
                    WaxStampHead.DestroyGenerated(generated);
                }
            }

            // 将来のシルエット型ヘッド対応確認：PatternResource と明示 Outline を併せ持つ定義なら非円形が有効になる。
            var silhouetteDef = new WaxHeadDefinition
            {
                HeadId = "silhouette-test",
                DisplayName = "シルエット試験",
                PatternResource = "goben-no-ume",
                Outline = WaxHeadOutline.Ellipse(14.5f, 10.75f),
                RadiusMm = 12.5f,
            };
            var silhouetteStamp = WaxHeadPatternLoader.LoadHead(silhouetteDef, out var silhouetteGenerated);
            try
            {
                Require(silhouetteStamp != null && silhouetteStamp.MaximumDepth > 0f
                    && silhouetteStamp.Outline == silhouetteDef.Outline && !silhouetteStamp.Outline.IsCircle,
                    "287 明示 Outline を持つシルエット型定義で非円形輪郭が有効になりませんでした。");
            }
            finally
            {
                WaxStampHead.DestroyGenerated(silhouetteGenerated);
            }

            foreach (var blankId in expectedNonCircular)
            {
                var def = WaxHeadCatalog.Find(blankId);
                Require(def != null, $"287 無地形状ヘッド定義が見つかりません: {blankId}");
                var stamp = WaxHeadPatternLoader.LoadHead(def, out var generated);
                try
                {
                    Require(stamp != null && stamp.MaximumDepth == 0f
                        && stamp.Outline == def.Outline && !stamp.Outline.IsCircle,
                        $"287 無地形状ヘッドの非円形輪郭が保持されていません: {blankId}");
                }
                finally
                {
                    WaxStampHead.DestroyGenerated(generated);
                }
            }
        }

        private readonly struct PoolRadiiStats
        {
            internal readonly int validCount;
            internal readonly float mean;
            internal readonly float std;
            internal readonly float range;
            internal readonly float majorMean;
            internal readonly float minorMean;

            internal PoolRadiiStats(int validCount, float mean, float std, float range, float majorMean, float minorMean)
            {
                this.validCount = validCount;
                this.mean = mean;
                this.std = std;
                this.range = range;
                this.majorMean = majorMean;
                this.minorMean = minorMean;
            }
        }

        private static PoolRadiiStats MeasurePoolRadii(NativeArray<Vector2> depth, int size)
        {
            var radii = new float[AzimuthSamples];
            int valid = 0;
            float sum = 0f;
            float min = float.PositiveInfinity;
            float max = 0f;
            float stepMm = (2f * ViewHalfHeight) / size * 0.5f;
            float maxSearchMm = ViewHalfHeight - 0.5f;

            for (int i = 0; i < AzimuthSamples; i++)
            {
                float theta = 2f * Mathf.PI * i / AzimuthSamples;
                float dx = Mathf.Cos(theta);
                float dz = Mathf.Sin(theta);
                float lastHit = 0f;
                for (float r = stepMm; r <= maxSearchMm; r += stepMm)
                {
                    float wx = dx * r;
                    float wz = dz * r;
                    int px = Mathf.Clamp(Mathf.FloorToInt((wx / (2f * ViewHalfHeight) + 0.5f) * size), 0, size - 1);
                    int py = Mathf.Clamp(Mathf.FloorToInt((wz / (2f * ViewHalfHeight) + 0.5f) * size), 0, size - 1);
                    float eye = depth[py * size + px].x;
                    if (eye > 0f && float.IsFinite(eye))
                        lastHit = r;
                }
                radii[i] = lastHit;
                if (lastHit > 0f)
                {
                    valid++;
                    sum += lastHit;
                    if (lastHit < min) min = lastHit;
                    if (lastHit > max) max = lastHit;
                }
            }

            float mean = valid > 0 ? sum / valid : 0f;
            float variance = 0f;
            for (int i = 0; i < AzimuthSamples; i++)
            {
                if (radii[i] <= 0f) continue;
                float d = radii[i] - mean;
                variance += d * d;
            }
            float std = valid > 0 ? Mathf.Sqrt(variance / valid) : 0f;

            // Major axis sectors around 0° (0) and 180° (32), minor axis around 90° (16) and 270° (48)
            float majorSum = 0f; int majorCount = 0;
            float minorSum = 0f; int minorCount = 0;
            for (int offset = -2; offset <= 2; offset++)
            {
                foreach (int center in new[] { 0, AzimuthSamples / 2 })
                {
                    float v = radii[(center + offset + AzimuthSamples) % AzimuthSamples];
                    if (v > 0f) { majorSum += v; majorCount++; }
                }
                foreach (int center in new[] { AzimuthSamples / 4, (AzimuthSamples * 3) / 4 })
                {
                    float v = radii[(center + offset + AzimuthSamples) % AzimuthSamples];
                    if (v > 0f) { minorSum += v; minorCount++; }
                }
            }
            float majorMean = majorCount > 0 ? majorSum / majorCount : 0f;
            float minorMean = minorCount > 0 ? minorSum / minorCount : 0f;
            return new PoolRadiiStats(valid, mean, std, valid > 0 ? max - min : 0f, majorMean, minorMean);
        }
    }
}
#endif
