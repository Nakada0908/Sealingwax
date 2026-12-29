#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxPenOutlineChecks
    {
        private const float Step = WaxFluidSimulation.StepSeconds;
        private const float Gap = WaxFluidSimulation.RimPressGap;
        // 楕円ステップ専用の押し切り深さ。長半軸 14.5mm は円形の 12.5mm より長く、
        // 浅い 1.8mm では長軸端に物理的にリムがほぼ立たない（項目293の調査）。
        // マスク追随の検証が目的なので、実プレイ既定の押し切り深さ 1.1mm を使う。判定条件は不変更。
        private const float OvalPressGap = 1.1f;
        private const float Raised = WaxFluidDemo.RaisedStampHeight;
        private const int AzimuthSamples = WaxHeadOutline.SampleCount;
        private const int HeightGridSize = 128;
        private const float HeightCellSize = WaxFreehandPenLayer.Extent / HeightGridSize;
        private const int RimAzimuthBins = 720;
        private const float RimPeakFraction = 0.5f;
        private const float RimPeakMinReliefMm = 0.05f;
        private const float PatternDepthThreshold = 0.05f;
        private const int OutsideSurface = -2;
        private const int Land = -3;
        private const float TiltRadians = 8f * Mathf.Deg2Rad;
        private const float GrooveFixtureLandY = 3.0f;
        private const float FlatFixtureLandY = 1.0f;
        private static readonly Vector2 FixtureOrigin = new(2.25f, 0f);

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "283 流体ソルバーが見つかりません。");

            ComputeShader solver = null;
            WaxStampHead circleGenerated = null;
            WaxStampHead ovalGenerated = null;
            WaxStampHead shapedGenerated = null;
            try
            {
                solver = UnityEngine.Object.Instantiate(shader);
                using var fluid = new WaxFluidSimulation(WaxParticleResolution.Standard);
                fluid.Initialize(solver);
                var picker = new WaxFreehandSurfacePicker();

                if (reportProgress?.Invoke("円形ヘッドのマスク完全一致検証（溝・柄・実押印）", 0f) == true) yield break;

                // 1a) 傾斜直線溝フィクスチャ（WaxStampMode.Groove）
                fluid.SetStampMode(WaxStampMode.Groove);
                LoadTiltedGrooveFixture(fluid, FixtureOrigin, TiltRadians);
                float grooveStampHeight = GrooveFixtureLandY + fluid.CollisionRadius;
                picker.Build(fluid, FixtureOrigin, grooveStampHeight, WaxFluidDemo.VisualRadius, null, TiltRadians);
                AssertMatchesConstantRadiusReference(picker, fluid, FixtureOrigin, grooveStampHeight,
                    WaxFluidDemo.VisualRadius, null, TiltRadians, "円形・直線溝", requireGrooves: true);

                // 1b) 円形柄ヘッド（雪の結晶）合成フィクスチャ
                var circleHead = WaxStampHead.LoadSnowflake(out circleGenerated);
                Require(circleHead != null && circleHead.Outline.IsCircle,
                    "283 既定の雪の結晶ヘッドが円形判定ではありません。");
                fluid.SetStampMode(WaxStampMode.Product, circleHead);
                LoadShapedRimFixture(fluid, FixtureOrigin, circleHead.Outline, circleHead.Heightfield, circleHead.MaximumDepth);
                float flatStampHeight = FlatFixtureLandY + fluid.CollisionRadius;
                picker.Build(fluid, FixtureOrigin, flatStampHeight, WaxFluidDemo.VisualRadius, circleHead.Heightfield, 0f);
                AssertMatchesConstantRadiusReference(picker, fluid, FixtureOrigin, flatStampHeight,
                    WaxFluidDemo.VisualRadius, circleHead.Heightfield, 0f, "円形・雪の結晶", requireGrooves: true);

                // 1c) 円形柄ヘッドの実押印・成形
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
                Require(fluid.FormedStamp != null && fluid.FormedStamp.Outline.IsCircle,
                    "283 円形ヘッドの FormedStamp が円形判定ではありません。");
                picker.Build(fluid, Vector2.zero, circleHeight, WaxFluidDemo.VisualRadius, circleHead.Heightfield, 0f);
                AssertMatchesConstantRadiusReference(picker, fluid, Vector2.zero, circleHeight,
                    WaxFluidDemo.VisualRadius, circleHead.Heightfield, 0f, "円形・実押印", requireGrooves: false);

                onJudgmentLine?.Invoke("PASS 283 円形ヘッドのマスクが従来 R=12.5mm と全 262144 テクセル完全一致（溝・柄・実押印）");
                yield return null;

                if (reportProgress?.Invoke("無地形状ヘッド3点（楕円・四角・六角）のマスク追随検証", 0.30f) == true) yield break;

                // 2) 無地形状ヘッド3点（blank-004 楕円, blank-010 四角, blank-016 六角）
                foreach (string headId in new[] { "blank-004", "blank-010", "blank-016" })
                {
                    var def = WaxHeadCatalog.Find(headId);
                    Require(def != null, $"283 ヘッド定義が見つかりません: {headId}");
                    WaxStampHead generated = null;
                    try
                    {
                        var head = WaxHeadPatternLoader.LoadHead(def, out generated);
                        Require(head != null && !head.Outline.IsCircle,
                            $"283 無地形状ヘッドの読み込みに失敗しました: {headId}");
                        fluid.SetStampMode(WaxStampMode.Product, head);
                        LoadShapedRimFixture(fluid, FixtureOrigin, head.Outline, head.Heightfield, head.MaximumDepth);
                        picker.Build(fluid, FixtureOrigin, flatStampHeight, WaxFluidDemo.VisualRadius, head.Heightfield, 0f);

                        VerifyShapedRimPerimeter(picker, FixtureOrigin, head.Outline, headId);
                        VerifyBlankHeadCrossRadius(picker, FixtureOrigin, headId);
                    }
                    finally
                    {
                        WaxStampHead.DestroyGenerated(generated);
                    }
                }
                onJudgmentLine?.Invoke("PASS 283 無地形状ヘッド3点（楕円・四角・六角）でマスク外周とペン着色が r(θ) に追随");
                yield return null;

                if (reportProgress?.Invoke("非円形柄ヘッド（五弁の梅）のマスク追随検証", 0.55f) == true) yield break;

                // 3) 非円形シルエット柄ヘッド（287 以降は明示輪郭付き定義で有効になるため、五弁の梅の導出輪郭を明示指定して検証）
                var shapedBase = WaxHeadCatalog.Find("pattern-goben-no-ume");
                byte[] shapedLum = WaxHeadPatternLoader.LoadLuminance(shapedBase.PatternResource);
                ushort[] shapedPixels = WaxHeadPatternData.ConvertBakeLuminance(shapedLum);
                var shapedDef = new WaxHeadDefinition
                {
                    HeadId = shapedBase.HeadId,
                    DisplayName = shapedBase.DisplayName,
                    PatternResource = shapedBase.PatternResource,
                    Outline = WaxHeadOutline.FromHeightfield(shapedPixels, shapedBase.RadiusMm),
                    RadiusMm = shapedBase.RadiusMm,
                };
                var shapedHead = WaxHeadPatternLoader.LoadPatternHead(shapedDef, out shapedGenerated);
                Require(shapedHead != null && !shapedHead.Outline.IsCircle
                    && shapedHead.Outline.MaxRadius > shapedHead.Outline.MinRadius + 0.5f,
                    $"283 非円形柄ヘッドの読み込み・輪郭導出が不正です: pattern-goben-no-ume");
                fluid.SetStampMode(WaxStampMode.Product, shapedHead);
                LoadShapedRimFixture(fluid, FixtureOrigin, shapedHead.Outline, shapedHead.Heightfield, shapedHead.MaximumDepth);
                picker.Build(fluid, FixtureOrigin, flatStampHeight, WaxFluidDemo.VisualRadius, shapedHead.Heightfield, 0f);
                VerifyPatternHeadRimAndGroove(picker, FixtureOrigin, shapedHead);
                onJudgmentLine?.Invoke("PASS 283 非円形柄ヘッド（五弁の梅）で外周リムマスクが輪郭に追随し柄溝吸着も維持");
                yield return null;

                if (reportProgress?.Invoke("実押印の楕円ヘッド（blank-004）でマスク追随検証", 0.75f) == true) yield break;

                // 4) 実押印・成形した楕円ヘッド（blank-004）
                var ovalDef = WaxHeadCatalog.Find("blank-004");
                var ovalHead = WaxHeadPatternLoader.LoadHead(ovalDef, out ovalGenerated);
                Require(ovalHead != null && !ovalHead.Outline.IsCircle,
                    "283 楕円ヘッド（blank-004）の読み込みに失敗しました。");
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
                    "283 楕円ヘッドの FormedStamp が非円形になっていません。");
                picker.Build(fluid, Vector2.zero, ovalHeight, WaxFluidDemo.VisualRadius, ovalHead.Heightfield, 0f);

                MeasureRimRadii(picker, out var innerRimR, out var outerRimR, out int validCount);
                ComputeAxisSectorMeans(innerRimR, out float majorInnerMean, out float minorInnerMean, out int majorCount, out int minorCount);
                ComputeAxisSectorMeans(outerRimR, out float majorOuterMean, out float minorOuterMean, out _, out _);
                Require(validCount >= 56 && majorCount >= 8 && minorCount >= 8,
                    FormattableString.Invariant($"283 実押印楕円ヘッドの有効リム方位数が不足しています: valid={validCount}/64 major={majorCount} minor={minorCount}"));
                Require(majorOuterMean > minorOuterMean + 1.5f && majorInnerMean > minorInnerMean + 1.5f,
                    FormattableString.Invariant($"283 実押印楕円ヘッドのリムマスクが長軸/短軸輪郭に追随していません: outer={majorOuterMean:F2}/{minorOuterMean:F2} inner={majorInnerMean:F2}/{minorInnerMean:F2}"));
                Require(!picker.CanPaintAt(Vector2.zero)
                    && !picker.CanPaintAt(new Vector2(12.5f, 0f))
                    && !picker.CanPaintAt(new Vector2(-12.5f, 0f)),
                    "283 実押印楕円ヘッドの内側陸地が塗布可能と判定されました。");
                onJudgmentLine?.Invoke(FormattableString.Invariant(
                    $"PASS 283 実押印の楕円ヘッドでリムマスク外周・内周が長軸/短軸輪郭に追随 (outer={majorOuterMean:F2}/{minorOuterMean:F2}mm inner={majorInnerMean:F2}/{minorInnerMean:F2}mm valid={validCount}/64)"));
            }
            finally
            {
                WaxStampHead.DestroyGenerated(circleGenerated);
                WaxStampHead.DestroyGenerated(ovalGenerated);
                WaxStampHead.DestroyGenerated(shapedGenerated);
                if (solver != null) UnityEngine.Object.DestroyImmediate(solver);
            }
        }

        private static void LoadTiltedGrooveFixture(WaxFluidSimulation fluid, Vector2 origin, float tiltRadians)
        {
            const float spacing = WaxFluidSimulation.Spacing;
            float slope = Mathf.Tan(tiltRadians);
            float halfGroove = fluid.GrooveWidth * 0.5f;
            const float maxRadius = 16.5f;
            int halfColumns = Mathf.CeilToInt(maxRadius / spacing);
            var positions = new List<Vector4>();
            for (int z = -halfColumns; z <= halfColumns; z++)
            for (int x = -halfColumns; x <= halfColumns; x++)
            {
                var local = new Vector2(x * spacing, z * spacing);
                float r = local.magnitude;
                if (r > maxRadius) continue;
                float y = GrooveFixtureLandY + slope * local.x;
                if (r < WaxFluidSimulation.StampRadius)
                {
                    if (Mathf.Abs(local.x) < halfGroove && Mathf.Abs(local.y) >= 1.5f)
                        y += WaxFluidSimulation.GrooveDepth;
                }
                else if (r < WaxFluidSimulation.StampRadius + 0.75f)
                {
                    y += 2f * spacing;
                }
                else if (r <= WaxFluidSimulation.StampRadius + 2.5f)
                {
                    y += 3f * spacing;
                }
                else
                {
                    y += spacing;
                }
                positions.Add(new Vector4(origin.x + local.x, y, origin.y + local.y, 1f));
            }
            // Keep one particle near the tray floor so CapturePouredWax accepts the tilted fixture.
            positions.Add(new Vector4(origin.x, FlatFixtureLandY, origin.y, 1f));
            CommitFixture(fluid, positions, "傾斜直線溝");
        }

        private static void LoadShapedRimFixture(WaxFluidSimulation fluid, Vector2 origin,
            WaxHeadOutline outline, Texture2D heightfield, float maxDepth)
        {
            const float spacing = WaxFluidSimulation.Spacing;
            float maxExtent = outline.MaxRadius + 4.5f;
            int halfColumns = Mathf.CeilToInt(maxExtent / spacing);
            float patternTopOffset = Mathf.Max(spacing, maxDepth);
            var positions = new List<Vector4>();
            for (int z = -halfColumns; z <= halfColumns; z++)
            for (int x = -halfColumns; x <= halfColumns; x++)
            {
                var local = new Vector2(x * spacing, z * spacing);
                float dr = local.magnitude - outline.Sample(local);
                if (dr > 4.2f) continue;
                float y = FlatFixtureLandY;
                if (dr < 0f)
                {
                    if (heightfield != null && WaxStampHeightfield.Sample(heightfield, local) >= 0.30f)
                        y += patternTopOffset;
                }
                else if (dr < 0.75f)
                {
                    y += 2f * spacing;
                }
                else if (dr <= 2.4f)
                {
                    y += 3f * spacing;
                }
                else
                {
                    y += spacing;
                }
                positions.Add(new Vector4(origin.x + local.x, y, origin.y + local.y, 1f));
            }
            CommitFixture(fluid, positions, "輪郭リム");
        }

        private static void CommitFixture(WaxFluidSimulation fluid, List<Vector4> positions, string label)
        {
            Require(positions.Count > 0 && positions.Count <= fluid.Capacity,
                $"283 {label}フィクスチャの粒子数が容量外です: {positions.Count}/{fluid.Capacity}");
            var colors = new Vector3Int[positions.Count];
            Array.Fill(colors, WaxParticleColor.RedUnits);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), $"283 {label}フィクスチャを生成できません。");
            fluid.Reset();
            fluid.ReadThermalSummary();
            Require(fluid.CanReleaseHead, $"283 {label}フィクスチャが固化していません。");
        }

        internal static void AssertMatchesConstantRadiusReference(WaxFreehandSurfacePicker picker,
            WaxFluidSimulation fluid, Vector2 origin, float referenceHeight, float particleRadius,
            Texture2D imprintHeightfield, float tiltRadians, string label, bool requireGrooves)
        {
            const int resolution = WaxFreehandPenLayer.Resolution;
            const float pitch = WaxFreehandPenLayer.TexelSize;
            const float halfExtent = WaxFreehandPenLayer.HalfExtent;
            const float stampRadius = WaxFluidSimulation.StampRadius;
            float shoulderRadius = stampRadius - fluid.ParticleSpacing;
            float landHeight = referenceHeight + particleRadius - fluid.CollisionRadius;
            float slope = Mathf.Tan(tiltRadians);
            WaxFormedStamp formed = fluid.FormedStamp;
            bool hasFormedPattern = formed != null && formed.Heightfield == imprintHeightfield;

            const float radiansPerBin = 2f * Mathf.PI / RimAzimuthBins;
            var expectedPeak = new float[RimAzimuthBins];
            for (int bin = 0; bin < RimAzimuthBins; bin++)
            {
                float angle = bin * radiansPerBin;
                var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
                float peak = 0f;
                for (float r = stampRadius; r <= halfExtent; r += HeightCellSize)
                {
                    Vector2 offset = dir * r;
                    float surface = picker.SampleHeight(origin.x + offset.x, origin.y + offset.y);
                    if (surface <= 0f) continue;
                    float relief = surface - (landHeight + slope * offset.x);
                    peak = Mathf.Max(peak, relief);
                }
                expectedPeak[bin] = peak;
            }

            int mismatches = 0;
            int rimCount = 0;
            int landCount = 0;
            int grooveCount = 0;
            for (int z = 0; z < resolution; z++)
            for (int x = 0; x < resolution; x++)
            {
                int index = z * resolution + x;
                var local = new Vector2((x + 0.5f) * pitch - halfExtent, (z + 0.5f) * pitch - halfExtent);
                float surface = picker.SampleHeight(origin.x + local.x, origin.y + local.y);
                int actual = picker.PaintRegionAt(index);

                int expected;
                if (surface <= 0f)
                {
                    expected = OutsideSurface;
                }
                else
                {
                    float landAtX = landHeight + slope * local.x;
                    if (local.sqrMagnitude >= stampRadius * stampRadius)
                    {
                        float angle = Mathf.Atan2(local.y, local.x);
                        int bin = (Mathf.RoundToInt(angle / radiansPerBin) + RimAzimuthBins) % RimAzimuthBins;
                        float peak = expectedPeak[bin];
                        expected = peak > RimPeakMinReliefMm
                            && surface - landAtX > RimPeakFraction * peak ? WaxFreehandSurfacePicker.Rim : Land;
                    }
                    else
                    {
                        float depth = imprintHeightfield != null
                            ? WaxStampHeightfield.Sample(imprintHeightfield, local)
                            : Mathf.Abs(local.x) < fluid.GrooveWidth * 0.5f ? WaxFluidSimulation.GrooveDepth : 0f;
                        if (depth < PatternDepthThreshold)
                        {
                            bool raisedShoulder = local.sqrMagnitude >= shoulderRadius * shoulderRadius
                                && surface >= landAtX + fluid.ParticleSpacing * 0.5f;
                            expected = raisedShoulder ? WaxFreehandSurfacePicker.Rim : Land;
                        }
                        else
                        {
                            float minimumRelief = Mathf.Max(0f, depth - fluid.ParticleSpacing);
                            bool hasRelief = minimumRelief == 0f || surface >= landAtX + minimumRelief;
                            if (hasFormedPattern && WaxStampHeightfield.Sample(formed.LocalFill, local) >= PatternDepthThreshold)
                                hasRelief = true;
                            expected = hasRelief ? 1 : Land;
                        }
                    }
                }

                bool matches = expected > 0 ? actual > 0 : actual == expected;
                if (!matches) mismatches++;
                if (expected == WaxFreehandSurfacePicker.Rim) rimCount++;
                else if (expected == Land) landCount++;
                else if (expected > 0) grooveCount++;
            }

            Require(mismatches == 0, $"283 {label} のマスクが従来 R=12.5mm と不一致です: mismatches={mismatches}");
            Require(rimCount > 0 && landCount > 0 && (!requireGrooves || grooveCount > 0),
                $"283 {label} の領域サンプルが不足しています: rim={rimCount} land={landCount} groove={grooveCount}");
        }

        private static void MeasureRimRadii(WaxFreehandSurfacePicker picker, out float[] innerRimR,
            out float[] outerRimR, out int validCount)
        {
            const int resolution = WaxFreehandPenLayer.Resolution;
            const float pitch = WaxFreehandPenLayer.TexelSize;
            const float halfExtent = WaxFreehandPenLayer.HalfExtent;
            float scanStep = pitch * 0.5f;

            innerRimR = new float[AzimuthSamples];
            outerRimR = new float[AzimuthSamples];
            validCount = 0;

            for (int k = 0; k < AzimuthSamples; k++)
            {
                float theta = 2f * Mathf.PI * k / AzimuthSamples;
                float dx = Mathf.Cos(theta);
                float dz = Mathf.Sin(theta);
                float first = -1f;
                float last = -1f;
                for (float r = 0f; r <= halfExtent; r += scanStep)
                {
                    int x = Mathf.FloorToInt((dx * r + halfExtent) / pitch);
                    int z = Mathf.FloorToInt((dz * r + halfExtent) / pitch);
                    if (x < 0 || x >= resolution || z < 0 || z >= resolution) break;
                    if (picker.PaintRegionAt(z * resolution + x) == WaxFreehandSurfacePicker.Rim)
                    {
                        if (first < 0f) first = r;
                        last = r;
                    }
                }
                if (first >= 0f)
                {
                    innerRimR[k] = first;
                    outerRimR[k] = last;
                    validCount++;
                }
            }
        }

        private static void VerifyShapedRimPerimeter(WaxFreehandSurfacePicker picker, Vector2 origin,
            WaxHeadOutline outline, string label)
        {
            MeasureRimRadii(picker, out var innerRimR, out var outerRimR, out int validCount);
            Require(validCount == AzimuthSamples,
                $"283 {label} の有効リム方位数が不足しています: {validCount}/{AzimuthSamples}");

            float minOffset = float.PositiveInfinity;
            float maxOffset = float.NegativeInfinity;
            float minOuter = float.PositiveInfinity;
            float maxOuter = float.NegativeInfinity;
            for (int k = 0; k < AzimuthSamples; k++)
            {
                float targetR = outline[k];
                float outerOffset = outerRimR[k] - targetR;
                Require(Mathf.Abs(innerRimR[k] - targetR) <= 1.5f,
                    FormattableString.Invariant($"283 {label} リム内周が輪郭から外れています: [{k}] inner={innerRimR[k]:F2} r={targetR:F2}"));
                Require(outerOffset >= 1.5f && outerOffset <= 3.9f,
                    FormattableString.Invariant($"283 {label} リム外周オフセットが範囲外です: [{k}] outer={outerRimR[k]:F2} r={targetR:F2} offset={outerOffset:F2}"));

                float theta = 2f * Mathf.PI * k / AzimuthSamples;
                Vector2 interior = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta)) * (targetR - 2.0f);
                Require(!picker.CanPaintAt(origin + interior),
                    FormattableString.Invariant($"283 {label} の内側陸地が塗布可能です: [{k}] r={targetR - 2.0f:F2}"));

                if (outerOffset < minOffset) minOffset = outerOffset;
                if (outerOffset > maxOffset) maxOffset = outerOffset;
                if (outerRimR[k] < minOuter) minOuter = outerRimR[k];
                if (outerRimR[k] > maxOuter) maxOuter = outerRimR[k];
            }

            Require(maxOffset - minOffset <= 1.5f,
                FormattableString.Invariant($"283 {label} のリム外周オフセットばらつきが大きすぎます: range={maxOffset - minOffset:F2}"));
            float expectedMinSpan = (outline.MaxRadius - outline.MinRadius) * 0.6f;
            Require(maxOuter - minOuter >= expectedMinSpan,
                FormattableString.Invariant($"283 {label} のリム外周振幅が不足しています: actual={maxOuter - minOuter:F2} expected>={expectedMinSpan:F2}"));
        }

        private static void VerifyBlankHeadCrossRadius(WaxFreehandSurfacePicker picker, Vector2 origin, string headId)
        {
            if (headId == "blank-004")
            {
                AssertPaintable(picker, origin, new Vector2(0f, 11.75f), "楕円・短軸リム（R<12.5mm）");
                AssertUnpaintable(picker, origin, new Vector2(13.0f, 0f), "楕円・長軸内側陸（R>12.5mm）");
                AssertPaintable(picker, origin, new Vector2(16.0f, 0f), "楕円・長軸リム（R>14.5mm）");
            }
            else if (headId == "blank-010")
            {
                float invSqrt2 = 1f / Mathf.Sqrt(2f);
                var diag = new Vector2(invSqrt2, invSqrt2);
                AssertPaintable(picker, origin, new Vector2(11.5f, 0f), "四角・辺リム（R<12.5mm）");
                AssertUnpaintable(picker, origin, diag * 11.5f, "四角・対角内側陸");
                AssertPaintable(picker, origin, diag * 15.35f, "四角・対角リム");
            }
            else if (headId == "blank-016")
            {
                AssertUnpaintable(picker, origin, new Vector2(11.5f, 0f), "六角・頂点内側陸");
                AssertPaintable(picker, origin, new Vector2(14.8f, 0f), "六角・頂点リム");
                AssertPaintable(picker, origin, new Vector2(0f, 13.0f), "六角・辺リム");
            }
        }

        private static void AssertPaintable(WaxFreehandSurfacePicker picker, Vector2 origin, Vector2 local, string label)
        {
            Require(RegionAtLocal(picker, local) == WaxFreehandSurfacePicker.Rim && picker.CanPaintAt(origin + local),
                $"283 {label} が Rim として塗布可能と判定されませんでした: local={local}");
            using var pen = new WaxFreehandPenLayer();
            pen.SetOrigin(origin);
            Vector2 world = origin + local;
            pen.PaintSegment(world, world, 0.5f, WaxPenColor.Blue, picker);
            Require(pen.HasStrokes, $"283 {label} をペンで塗れませんでした: local={local}");
        }

        private static void AssertUnpaintable(WaxFreehandSurfacePicker picker, Vector2 origin, Vector2 local, string label)
        {
            Require(!picker.CanPaintAt(origin + local),
                $"283 {label} が塗布可能と判定されました: local={local}");
            using var pen = new WaxFreehandPenLayer();
            pen.SetOrigin(origin);
            Vector2 world = origin + local;
            pen.PaintSegment(world, world, 0.5f, WaxPenColor.Blue, picker);
            Require(!pen.HasStrokes, $"283 {label} にペンの色が付きました: local={local}");
        }

        private static void VerifyPatternHeadRimAndGroove(WaxFreehandSurfacePicker picker, Vector2 origin, WaxStampHead head)
        {
            WaxHeadOutline outline = head.Outline;
            MeasureRimRadii(picker, out var innerRimR, out var outerRimR, out int validCount);
            Require(validCount == AzimuthSamples,
                $"283 五弁の梅の有効リム方位数が不足しています: {validCount}/{AzimuthSamples}");

            int minIdx = 0;
            int maxIdx = 0;
            for (int k = 0; k < AzimuthSamples; k++)
            {
                float targetR = outline[k];
                float outerOffset = outerRimR[k] - targetR;
                Require(Mathf.Abs(innerRimR[k] - targetR) <= 1.5f,
                    FormattableString.Invariant($"283 五弁の梅 リム内周が輪郭から外れています: [{k}] inner={innerRimR[k]:F2} r={targetR:F2}"));
                Require(outerOffset >= 1.5f && outerOffset <= 3.9f,
                    FormattableString.Invariant($"283 五弁の梅 リム外周オフセットが範囲外です: [{k}] outer={outerRimR[k]:F2} r={targetR:F2} offset={outerOffset:F2}"));
                if (outline[k] < outline[minIdx]) minIdx = k;
                if (outline[k] > outline[maxIdx]) maxIdx = k;
            }
            Require(outerRimR[maxIdx] > outerRimR[minIdx],
                FormattableString.Invariant($"283 五弁の梅 の山側と谷側でリム外周が逆転または同一です: max={outerRimR[maxIdx]:F2} min={outerRimR[minIdx]:F2}"));

            float minAngle = 2f * Mathf.PI * minIdx / AzimuthSamples;
            var valleyRim = new Vector2(Mathf.Cos(minAngle), Mathf.Sin(minAngle)) * (outline.MinRadius + 1.2f);
            AssertPaintable(picker, origin, valleyRim, "五弁の梅・谷リム");

            bool foundGroove = false;
            Vector2 groovePoint = default;
            for (float z = -11f; z <= 11f && !foundGroove; z += 0.25f)
            for (float x = -11f; x <= 11f; x += 0.25f)
            {
                var local = new Vector2(x, z);
                if (local.magnitude >= outline.Sample(local) - 1.0f) continue;
                if (WaxStampHeightfield.Sample(head.Heightfield, local) < 0.30f) continue;
                if (RegionAtLocal(picker, local) <= 0) continue;
                groovePoint = local;
                foundGroove = true;
                break;
            }
            Require(foundGroove, "283 五弁の梅 の内側柄溝が見つかりませんでした。");
            Require(picker.CanPaintAt(origin + groovePoint)
                && picker.TrySnapToGroove(origin + groovePoint, 0.75f, out _),
                $"283 五弁の梅 の柄溝が吸着・塗布可能と判定されませんでした: {groovePoint}");
        }

        private static int RegionAtLocal(WaxFreehandSurfacePicker picker, Vector2 local)
        {
            const int resolution = WaxFreehandPenLayer.Resolution;
            int x = Mathf.FloorToInt((local.x + WaxFreehandPenLayer.HalfExtent) / WaxFreehandPenLayer.TexelSize);
            int z = Mathf.FloorToInt((local.y + WaxFreehandPenLayer.HalfExtent) / WaxFreehandPenLayer.TexelSize);
            if (x < 0 || x >= resolution || z < 0 || z >= resolution) return OutsideSurface;
            return picker.PaintRegionAt(z * resolution + x);
        }

        private static void ComputeAxisSectorMeans(float[] radii, out float majorMean, out float minorMean,
            out int majorCount, out int minorCount)
        {
            float majorSum = 0f; majorCount = 0;
            float minorSum = 0f; minorCount = 0;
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
            majorMean = majorCount > 0 ? majorSum / majorCount : 0f;
            minorMean = minorCount > 0 ? minorSum / minorCount : 0f;
        }
    }
}
#endif
