#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxBubbleChecks
    {
        internal const float FullBatchTemperature = 80f;
        internal const float FullBatchStirringSpeed = 3f;
        internal const int FullBatchStirringSteps = 480;
        internal const int FirstSeed = 6202;
        internal const int SeedCount = 8;

        [MenuItem("シーリングワックス/検証/個別チェック/06-2 注ぐ前からある気泡")]
        public static void Run()
        {
            var shader = LoadShaders();
            using (var fluid = new WaxFluidSimulation())
            {
                fluid.Initialize(shader);
                CheckBubbles(fluid);
            }
            // 06-1の既存の充填差の合格値は留保中なので変更せず、そのメニューも独立して残す。
            WaxHeadReleaseChecks.Run(); // 03-1～05-3 の既存回帰検証（03-2・04-2を含む）。
            Debug.Log("06-2 注ぐ前からある気泡のGPU検証に合格しました。注ぎ前の基準数、ヘッド下の保持、自由表面での終了、"
                + "部分注ぎと番号の引き継ぎ、固化・再融解、質量・色の保存、リセットおよび03-1～05-3を確認済み。");
        }

        internal static void CheckBubbles()
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(LoadShaders());
            CheckBubbles(fluid);
        }

        private static ComputeShader LoadShaders()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var display = Resources.Load<Shader>("WaxBubbles");
            Require(shader != null && display != null && display.isSupported && !ShaderUtil.ShaderHasError(display),
                "気泡の検証に必要なシェーダーを使用できません。");
            return shader;
        }

        private static void CheckBubbles(WaxFluidSimulation fluid)
        {
            CheckBubbleGateDistribution(fluid);
            CheckEmbossHeaterRemoval(fluid);
            CheckEmbossHeaterOverheat(fluid);
            CheckEmission(fluid);
            CheckMegaBubbleTail(fluid);
            CheckHeadContainment(fluid);
            CheckAdvectionAndEscape(fluid);
            CheckPartialPour(fluid);
            CheckFrozenAndRemelt(fluid);
            CheckFullBatch(fluid);
            CheckCarveBubblePits(fluid);
            fluid.Reset(true, true);
            Require(fluid.BornBubbleCount == 0, "従来の押印配置に気泡が残っています。");
            fluid.ResetSolidificationTrial();
            Require(fluid.BornBubbleCount == 0, "05-2の単色試験に前回の気泡が残っています。");
            fluid.ResetTrappedAirTrial(true);
            Require(fluid.BornBubbleCount == 0, "06-1の比較試験に前回の気泡が残っています。");
        }

        private static void CheckBubbleGateDistribution(WaxFluidSimulation fluid)
        {
            const int seedStart = 100000;
            const int sampleCount = 20000;
            int candleNoHeater = 0;
            int candleHeater = 0;
            int electricNoHeater = 0;
            int electricHeater = 0;
            int smallFew = 0;
            int largeMany = 0;
            int closedSeed = -1;
            int openSeed = -1;

            for (int i = 0; i < sampleCount; i++)
            {
                int seed = seedStart + i;
                var c0 = WaxBubbleGate.Evaluate(seed, WaxFurnace.Candle, false);
                var c1 = WaxBubbleGate.Evaluate(seed, WaxFurnace.Candle, true);
                var e0 = WaxBubbleGate.Evaluate(seed, WaxFurnace.Electric, false);
                var e1 = WaxBubbleGate.Evaluate(seed, WaxFurnace.Electric, true);
                if (c0.Passed)
                {
                    candleNoHeater++;
                    if (openSeed < 0) openSeed = seed;
                    if (c0.SizeTier == WaxBubbleSizeTier.Small && c0.CountTier == WaxBubbleCountTier.Few) smallFew++;
                    if (c0.SizeTier == WaxBubbleSizeTier.Large && c0.CountTier == WaxBubbleCountTier.Many) largeMany++;
                }
                else if (closedSeed < 0)
                {
                    closedSeed = seed;
                }
                if (c1.Passed) candleHeater++;
                if (e0.Passed) electricNoHeater++;
                if (e1.Passed) electricHeater++;
            }

            double rCandle = (double)candleNoHeater / sampleCount;
            double rHeater = (double)candleHeater / sampleCount;
            double rElectric = (double)electricNoHeater / sampleCount;
            double rElectricHeater = (double)electricHeater / sampleCount;
            double electricRatioNoHeater = WaxBubbleGate.EffectiveProbability(WaxFurnace.Electric, false)
                / WaxBubbleGate.EffectiveProbability(WaxFurnace.Candle, false);
            double electricRatioHeater = WaxBubbleGate.EffectiveProbability(WaxFurnace.Electric, true)
                / WaxBubbleGate.EffectiveProbability(WaxFurnace.Candle, true);

            Require(Math.Abs(rCandle - 1.0 / 20.0) < 0.006, $"基本ゲート率が 1/20 から乖離しています（{rCandle:F5}）。");
            Require(Math.Abs(rHeater - 1.0 / 30.0) < 0.005, $"ヒーター時ゲート率が 1/30 から乖離しています（{rHeater:F5}）。");
            Require(Math.Abs(rElectric - (1.0 / 20.0) * 0.70) < 0.005, $"電気炉ゲート率が 1/20×0.70 から乖離しています（{rElectric:F5}）。");
            Require(Math.Abs(rElectricHeater - (1.0 / 30.0) * 0.70) < 0.005, $"電気炉+ヒーター時ゲート率が 1/30×0.70 から乖離しています（{rElectricHeater:F5}）。");
            Require(Math.Abs(electricRatioNoHeater - 0.70) < 1e-5 && Math.Abs(electricRatioHeater - 0.70) < 1e-5,
                $"電気炉補正が1回だけの×0.70になっていません（{electricRatioNoHeater:F5}, {electricRatioHeater:F5}）。");
            Require(smallFew > largeMany * 10 && (double)largeMany / sampleCount < 0.002,
                $"入れ子分布で大きい×多いが激レアになっていません（smallFew={smallFew}, largeMany={largeMany}）。");

            // ゲート不通過シードでは高撹拌率でも発生0、通過シードでは上限個数以内で発生することを確認。
            Require(closedSeed >= 0 && openSeed >= 0, "ゲート開閉の検証シードを見つけられません。");
            fluid.SetBubbleGateBypass(false);
            fluid.SetFurnace(WaxFurnace.Candle);
            fluid.SetBubbleEmissionRates(30f, 0f);
            try
            {
                var closed = EmitControlled(fluid, closedSeed, 24f);
                Require(Born(closed) == 0, $"ゲート不通過シード（{closedSeed}）で気泡が発生しました（born={Born(closed)}）。");
                var opened = EmitControlled(fluid, openSeed, 24f);
                int openBorn = Born(opened);
                int openCap = WaxBubbleGate.Evaluate(openSeed, WaxFurnace.Candle, false).MaxBubbleCount;
                Require(openBorn > 0 && openBorn <= openCap,
                    $"ゲート通過シード（{openSeed}）の発生数（{openBorn}）が 1..{openCap} の範囲外です。");
            }
            finally
            {
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetBubbleSeed(FirstSeed);
            }
            Debug.Log($"[82] 気泡ゲート分布 PASS: base={rCandle:F5} heater={rHeater:F5} "
                + $"electric={rElectric:F5} electric+heater={rElectricHeater:F5} smallFew={smallFew} largeMany={largeMany}");
        }

        private static void CheckEmbossHeaterRemoval(WaxFluidSimulation fluid)
        {
            const float rimX = WaxFluidSimulation.StampRadius + 2.0f; // 14.5mm: フチ加熱ゾーン内、スタンプ外。
            var points = new[] { new Vector4(rimX, WaxFluidSimulation.ParticleRadius, 0f, 1f) };
            Prepare(fluid, points, 45f);
            fluid.SetWaxKind(WaxKind.Tenacious);
            Seed(fluid, 5, 0, Vector3.up * 0.2f, 0.30f);
            fluid.Step(true, 2.3f, 0f);
            fluid.ReadBubbles();
            Require(fluid.FrozenBubbleCount == 1, "フチに配置した気泡が固化状態になりません。");

            fluid.SetRimEmbossHeater(true, 0f);
            Steps(fluid, 24, true); // 0.20秒照射（除去時間0.15秒超）
            fluid.SetRimEmbossHeater(false);
            fluid.ReadBubbles();
            var thermal = new Vector4[1];
            fluid.ThermalState.GetData(thermal, 0, 0, 1);
            Require(fluid.BubbleSamples[5].Phase == 4 && fluid.HeaterRemovedBubbleCount == 1
                && fluid.FrozenBubbleCount == 0 && fluid.MobileBubbleCount == 0,
                $"エンボスヒーターでフチ表面の気泡が消えません（phase={fluid.BubbleSamples[5].Phase}）。");
            Require(thermal[0].x > 45f && thermal[0].x <= fluid.TemperatureLimit,
                $"エンボスヒーターでフチ温度が上昇していません（T={thermal[0].x:F2}℃）。");
            CheckTotals(fluid, 1, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits));
            Debug.Log($"[82] エンボスヒーター気泡除去 PASS: removed={fluid.HeaterRemovedBubbleCount} T={thermal[0].x:F2}℃");
        }

        private static void CheckEmbossHeaterOverheat(WaxFluidSimulation fluid)
        {
            const float rimX = WaxFluidSimulation.StampRadius + 2.0f;
            float spacing = WaxFluidSimulation.Spacing;
            var points = new List<Vector4>();
            for (int y = 0; y < 3; y++)
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
                points.Add(new Vector4(rimX + x * spacing, WaxFluidSimulation.ParticleRadius + y * spacing, z * spacing, 1f));
            Prepare(fluid, points.ToArray(), 50f);
            fluid.SetWaxKind(WaxKind.Tenacious); // 融点 70℃
            // ゲート不通過シードでも過熱沸騰の逆効果が発生することを確認。
            int closedSeed = 100000;
            while (WaxBubbleGate.Evaluate(closedSeed, WaxFurnace.Candle, true).Passed) closedSeed++;
            fluid.SetBubbleSeed(closedSeed);
            float initialMaxY = points.Max(p => p.y);

            fluid.SetRimEmbossHeater(true, 0f);
            Steps(fluid, 300, true); // 2.5秒過熱
            fluid.SetRimEmbossHeater(false);
            fluid.ReadBubbles();
            var thermal = new Vector4[points.Count];
            fluid.ThermalState.GetData(thermal, 0, 0, points.Count);
            Vector4[] afterPositions = Positions(fluid);
            float maxTemp = thermal.Max(t => t.x);
            int liquidCount = thermal.Count(t => t.z < 0.5f);
            float afterMaxY = afterPositions.Max(p => p.y);
            Require(maxTemp >= WaxFluidSimulation.EmbossHeaterOverheatTemperature && maxTemp <= fluid.TemperatureLimit,
                $"過熱で90℃超の過熱域に到達しません（maxTemp={maxTemp:F2}℃）。");
            Require(liquidCount > 0 && afterMaxY < initialMaxY - 0.05f,
                $"過熱でフチの再溶融・形状崩れが起きません（liquid={liquidCount}, maxY {initialMaxY:F3}->{afterMaxY:F3}）。");
            Require(fluid.BoilBubbleCount > 0,
                $"過熱で沸騰気泡が発生しません（boil={fluid.BoilBubbleCount}, born={fluid.BornBubbleCount}）。");
            WaxColorTotals expectedColors = WaxColorTotals.Zero;
            for (int i = 0; i < points.Count; i++)
                expectedColors += i % 2 == 0 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
            CheckTotals(fluid, points.Count, expectedColors);
            Debug.Log($"[82] エンボスヒーター過熱逆効果 PASS: maxTemp={maxTemp:F2}℃ liquid={liquidCount}/{points.Count} "
                + $"maxY={initialMaxY:F3}->{afterMaxY:F3}mm boil={fluid.BoilBubbleCount}");
        }

        private static void CheckEmission(WaxFluidSimulation fluid)
        {
            fluid.SetBubbleGateBypass(true);
            try
            {
            // 仮: 小配置でも抽選を十分観測するため、この試験だけ撹拌頻度を18/秒にする。
            fluid.SetBubbleEmissionRates(18f, 0f);
            var first = EmitControlled(fluid, 6202, 12f);
            var repeat = EmitControlled(fluid, 6202, 12f);
            int slow = Born(first);
            Require(slow > 0 && slow < WaxFluidSimulation.BubbleCapacity, "確率発生を確認できません。");
            for (int i = 0; i < first.Length; i++)
            {
                Same(first[i].PositionRadius, repeat[i].PositionRadius, "同じ乱数と操作で気泡を再現できません。");
                Same(first[i].State, repeat[i].State, "同じ乱数で気泡の発生記録が変わりました。");
            }
            int slowTotal = 0;
            int fastTotal = 0;
            bool seedDifference = false;
            for (int seed = FirstSeed; seed < FirstSeed + SeedCount; seed++)
            {
                var gentle = EmitControlled(fluid, seed, 12f);
                var fast = EmitControlled(fluid, seed, 24f);
                slowTotal += Born(gentle);
                fastTotal += Born(fast);
                for (int i = 0; i < gentle.Length; i++)
                    seedDifference |= !gentle[i].PositionRadius.Equals(first[i].PositionRadius);
            }
            Require(fastTotal > slowTotal && seedDifference, "混ぜる速さまたは乱数を変えても発生結果が変わりません。");
            Require(Born(EmitControlled(fluid, 6202, 0f)) == 0, "動かさない棒から気泡が発生しました。");
            Prepare(fluid, new[] { SpoonPoint(fluid, 8f) }, 25f);
            fluid.SetStirrer(true, SpoonPoint(fluid, 8f), Vector3.forward * 24f);
            Steps(fluid, 120);
            fluid.ReadBubbles();
            Require(fluid.BornBubbleCount == 0, "固化した蝋に気泡が発生しました。");

            // 実際に縁を越える瞬間の抽選。仮の高い率で小配置の偶然の未発生を避ける。
            fluid.SetBubbleEmissionRates(0f, 100f);
            Prepare(fluid, new[] { SpoonPoint(fluid, -WaxFluidSimulation.SpoonRadius + fluid.CollisionRadius + 0.01f) });
            Steps(fluid, 30);
            fluid.ReadBubbles();
            Require(fluid.BornBubbleCount == 0, "注ぐ前の水平なスプーンで気泡が発生しました。");
            fluid.SetSpoonPose(75f, 0f);
            const int maxPourSteps = 120; // 縁のすぐ内側にある1粒の流出を最大1秒待つ。
            const int pourCheckInterval = 10;
            int pourSteps = 0;
            int pouredParticles;
            do
            {
                Steps(fluid, pourCheckInterval);
                pourSteps += pourCheckInterval;
                pouredParticles = fluid.ReadPouredCount();
            } while (pouredParticles == 0 && pourSteps < maxPourSteps);
            fluid.ReadBubbles();
            Require(pouredParticles > 0, $"{pourSteps}ステップ待っても粒子が縁を越えませんでした。"
                + $" born={fluid.BornBubbleCount} poured={fluid.PouredBubbleCount}");
            Require(fluid.BornBubbleCount > 0 && fluid.PouredBubbleCount == fluid.BornBubbleCount,
                "縁を越えた時に注ぎ由来の気泡を追跡できません。");
            foreach (WaxBubble bubble in fluid.BubbleSamples)
                if (bubble.Phase != 0) Require(bubble.State.w == 2f, "注ぎ由来の発生源が記録されません。");
            int born = fluid.BornBubbleCount;
            fluid.SetBubbleEmissionRates(0f, 0f);
            Steps(fluid, 60);
            fluid.ReadBubbles();
            Require(fluid.BornBubbleCount == born, "発生率0で泡が増減しました。");

            // 上限後も既存番号を上書きしない。脱出済みの記録も保存する。
            var full = new WaxBubble[WaxFluidSimulation.BubbleCapacity];
            for (int i = 0; i < full.Length; i++) full[i] = new WaxBubble { State = new Vector4(3f, 1f, 0f, 2f) };
            fluid.Bubbles.SetData(full);
            Steps(fluid, 30);
            fluid.ReadBubbles();
            Require(fluid.BornBubbleCount == full.Length && fluid.EscapedBubbleCount == full.Length,
                "記録上限を超えて既存の泡を上書きしました。");
            fluid.SetBubbleEmissionRates(WaxFluidSimulation.BubbleStirringRate, WaxFluidSimulation.BubblePouringRate);
            fluid.SetBubbleSeed(6202);
            }
            finally
            {
                fluid.SetBubbleGateBypass(false);
                fluid.SetFurnace(WaxFurnace.Candle);
                fluid.SetBubbleSeed(FirstSeed);
            }
        }

        private static void CheckMegaBubbleTail(WaxFluidSimulation fluid)
        {
            const int megaSeedStart = FirstSeed + 100;
            const int megaSeedCount = 16;
            const int stepsPerSeed = 100;
            const double minMegaFraction = 0.001;
            const double maxMegaFraction = 0.012;
            int totalBorn = 0;
            int megaCount = 0;
            Vector4 point = SpoonPoint(fluid, 8f);
            fluid.SetBubbleGateBypass(true);
            try
            {
                // 暫定: 1粒子・高撹拌率で多数の発生標本（≥1000個）を短時間に決定論的に取得する。
                fluid.SetBubbleEmissionRates(300f, 0f);
                for (int s = 0; s < megaSeedCount; s++)
                {
                    Prepare(fluid, new[] { point });
                    fluid.SetBubbleSeed(megaSeedStart + s);
                    for (int step = 0; step < stepsPerSeed; step++)
                    {
                        fluid.Positions.SetData(new[] { point });
                        fluid.ThermalState.SetData(new[] { new Vector4(80f, 0f, 0f, 0f) });
                        fluid.SetStirrer(true, point, Vector3.forward * 12f);
                        fluid.Step(false, 28f, 0f);
                    }
                    fluid.ReadBubbles();
                    foreach (WaxBubble bubble in fluid.BubbleSamples)
                    {
                        if (bubble.Phase == 0) continue;
                        float radius = bubble.PositionRadius.w;
                        Require(IsValidBubbleRadius(radius),
                            $"メガ気泡テール検証で半径 {radius:F3}mm が許容区間外です。");
                        totalBorn++;
                        if (radius > WaxFluidSimulation.BubbleMaximumRadius) megaCount++;
                    }
                }
            }
            finally
            {
                fluid.SetBubbleGateBypass(false);
                fluid.SetBubbleEmissionRates(WaxFluidSimulation.BubbleStirringRate, WaxFluidSimulation.BubblePouringRate);
                fluid.SetBubbleSeed(FirstSeed);
            }
            Require(totalBorn >= 1000, $"メガ気泡テール検証の標本数が不足しています（born={totalBorn} < 1000）。");
            double megaFraction = (double)megaCount / totalBorn;
            bool pass = megaFraction >= minMegaFraction && megaFraction <= maxMegaFraction;
            string summary = $"[06-2] メガ気泡テール born={totalBorn} mega={megaCount} rate={megaFraction:F5} "
                + $"許容=[{minMegaFraction:F3}, {maxMegaFraction:F3}] {(pass ? "PASS" : "FAIL")}";
            Debug.Log(summary);
            Require(pass, summary);
        }

        private static void CheckCarveBubblePits(WaxFluidSimulation fluid)
        {
            const int size = 384;
            const float halfSize = 16f;
            const float cameraY = 32f;
            const float spacing = WaxFluidSimulation.Spacing;
            const float marginMm = 0.05f;
            const float sunkenMarginMm = 0.15f;
            const float bubbleRadius = 0.50f;

            Require(SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                "気泡削り検証には GPU 読み戻しと ARGBFloat が必要です。");

            var points = new List<Vector4>();
            for (int x = -19; x <= 19; x++)
            for (int z = -19; z <= 19; z++)
            {
                if (x * x + z * z > 19 * 19) continue;
                for (int y = 0; y < 4; y++)
                    points.Add(new Vector4(x * spacing, WaxFluidSimulation.ParticleRadius + y * spacing, z * spacing, 1f));
            }
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(points.ToArray(), points.Count, temperature: 25f) && fluid.CapturePouredWax(),
                "気泡削り検証用の円盤を準備できません。");
            fluid.Reset();

            var cameraObject = new GameObject("気泡削り 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(size, size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            WaxStampHead generatedHead = null;
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = halfSize;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.transform.SetPositionAndRotation(Vector3.up * cameraY, Quaternion.Euler(90f, 0f, 0f));
                camera.GetUniversalAdditionalCameraData();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の気泡削り検証カメラを描画できません。");

                using var density = new WaxDensityFieldRenderer(camera, fluid) { UseRimRounding = false, Enabled = true };
                Require(density.Error == null, density.Error);
                density.EnableDepthCapture();

                Vector2[] CaptureDepth()
                {
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    Require(density.CapturedDepth != null && density.CapturedDepth.width == size && density.CapturedDepth.height == size,
                        "気泡削り検証の深度解像度が違います。");
                    var readback = AsyncGPUReadback.Request(density.CapturedDepth);
                    readback.WaitForCompletion();
                    Require(!readback.hasError, "気泡削り検証の深度読み戻しに失敗しました。");
                    return readback.GetData<Vector2>().ToArray();
                }

                bool SampleHeight(Vector2[] depth, Vector2 worldXZ, out float height)
                {
                    int px = Mathf.Clamp(Mathf.FloorToInt((worldXZ.x + halfSize) / (2f * halfSize) * size), 0, size - 1);
                    int py = Mathf.Clamp(Mathf.FloorToInt((worldXZ.y + halfSize) / (2f * halfSize) * size), 0, size - 1);
                    float eye = depth[py * size + px].x;
                    if (eye <= 0f) { height = 0f; return false; }
                    height = cameraY - eye;
                    return true;
                }

                (float posMaxX, float negMaxX) MeasureRimExtents(Vector2[] depth)
                {
                    float posMax = 0f;
                    float negMax = 0f;
                    float pixelStep = 2f * halfSize / size;
                    for (int py = 0; py < size; py++)
                    {
                        float wz = (py + 0.5f) * pixelStep - halfSize;
                        if (Mathf.Abs(wz) > 0.25f) continue;
                        for (int px = 0; px < size; px++)
                        {
                            if (depth[py * size + px].x <= 0f) continue;
                            float wx = (px + 0.5f) * pixelStep - halfSize;
                            if (wx > posMax) posMax = wx;
                            if (-wx > negMax) negMax = -wx;
                        }
                    }
                    return (posMax, negMax);
                }

                // 1) 表面直下の固化気泡が周辺アニュラスより明確に凹む（底抜けしない）。
                var empty = new WaxBubble[WaxFluidSimulation.BubbleCapacity];
                fluid.Bubbles.SetData(empty);
                Vector2[] bareDepth = CaptureDepth();
                var centerXZ = new Vector2(3f, 0f);
                Require(SampleHeight(bareDepth, centerXZ, out float bareCenterY), "基準円盤の中央深度を取得できません。");

                var interiorBubbles = new WaxBubble[WaxFluidSimulation.BubbleCapacity];
                interiorBubbles[0] = new WaxBubble
                {
                    PositionRadius = new Vector4(centerXZ.x, bareCenterY - 0.15f, centerXZ.y, bubbleRadius),
                    OffsetHost = new Vector4(0f, 0f, 0f, -1f),
                    State = new Vector4(2f, 1f, 0f, 1f)
                };
                fluid.Bubbles.SetData(interiorBubbles);
                Vector2[] pitDepth = CaptureDepth();
                Require(SampleHeight(pitDepth, centerXZ, out float pitCenterY) && pitCenterY > 0.35f,
                    $"気泡削りで中央が底抜けまたは未描画です（pitCenterY={pitCenterY:F3}）。");

                double annulusSum = 0.0;
                int annulusCount = 0;
                float stepMm = 2f * halfSize / size;
                float innerR = 1.5f * bubbleRadius;
                float outerR = 3.0f * bubbleRadius;
                for (int py = 0; py < size; py++)
                {
                    float wz = (py + 0.5f) * stepMm - halfSize;
                    if (Mathf.Abs(wz - centerXZ.y) > outerR) continue;
                    for (int px = 0; px < size; px++)
                    {
                        float wx = (px + 0.5f) * stepMm - halfSize;
                        float dist = Vector2.Distance(new Vector2(wx, wz), centerXZ);
                        if (dist < innerR || dist > outerR) continue;
                        float eye = pitDepth[py * size + px].x;
                        if (eye <= 0f) continue;
                        annulusSum += cameraY - eye;
                        annulusCount++;
                    }
                }
                Require(annulusCount > 0, "気泡削り検証の周辺アニュラス標本が0件です。");
                float annulusMeanY = (float)(annulusSum / annulusCount);
                float pitDrop = annulusMeanY - pitCenterY;
                Require(pitDrop >= marginMm,
                    $"気泡直上の表面凹みが不足しています（drop={pitDrop:F3}mm < {marginMm:F3}mm, center={pitCenterY:F3}, annulus={annulusMeanY:F3}）。");

                // 2) 外周に置いた気泡が反対側の縁より内側に欠ける、または明確に低くなる。
                (float barePosMaxX, _) = MeasureRimExtents(bareDepth);
                float rimProbeX = barePosMaxX - 0.35f;
                Require(SampleHeight(bareDepth, new Vector2(rimProbeX, 0f), out float bareRimY),
                    "基準円盤の縁高さを取得できません。");
                var rimBubbles = new WaxBubble[WaxFluidSimulation.BubbleCapacity];
                rimBubbles[0] = new WaxBubble
                {
                    PositionRadius = new Vector4(rimProbeX, bareRimY - 0.10f, 0f, bubbleRadius),
                    OffsetHost = new Vector4(0f, 0f, 0f, -1f),
                    State = new Vector4(2f, 1f, 0f, 1f)
                };
                fluid.Bubbles.SetData(rimBubbles);
                Vector2[] rimDepth = CaptureDepth();
                (float posMaxX, float negMaxX) = MeasureRimExtents(rimDepth);
                bool posHit = SampleHeight(rimDepth, new Vector2(rimProbeX, 0f), out float posRimY);
                bool negHit = SampleHeight(rimDepth, new Vector2(-rimProbeX, 0f), out float negRimY);
                float rimInwardNotch = negMaxX - posMaxX;
                float rimHeightDrop = posHit && negHit ? negRimY - posRimY : 0f;
                bool rimNotched = rimInwardNotch >= marginMm || (!posHit && negHit) || rimHeightDrop >= marginMm;
                Require(rimNotched,
                    $"外周気泡の輪郭欠け・低下を確認できません（inwardNotch={rimInwardNotch:F3}mm, heightDrop={rimHeightDrop:F3}mm, posHit={posHit}, negHit={negHit}）。");

                // 3) 表面下に沈んだ固化気泡（天井が表面下 0.35mm）も表面投影で明確に凹む（底抜けしない）。
                fluid.Bubbles.SetData(empty);
                var sunkenXZ = new Vector2(-3f, 0f);
                Require(SampleHeight(bareDepth, sunkenXZ, out float bareSunkenY),
                    "基準円盤の沈降位置深度を取得できません。");
                var sunkenBubbles = new WaxBubble[WaxFluidSimulation.BubbleCapacity];
                sunkenBubbles[0] = new WaxBubble
                {
                    PositionRadius = new Vector4(sunkenXZ.x, bareSunkenY - 0.35f - bubbleRadius, sunkenXZ.y, bubbleRadius),
                    OffsetHost = new Vector4(0f, 0f, 0f, -1f),
                    State = new Vector4(2f, 1f, 0f, 1f)
                };
                fluid.Bubbles.SetData(sunkenBubbles);
                Vector2[] sunkenDepth = CaptureDepth();
                Require(SampleHeight(sunkenDepth, sunkenXZ, out float sunkenCenterY) && sunkenCenterY > 0.35f,
                    $"沈降気泡の削りで中央が底抜けまたは未描画です（sunkenCenterY={sunkenCenterY:F3}）。");

                double sunkenAnnulusSum = 0.0;
                int sunkenAnnulusCount = 0;
                for (int py = 0; py < size; py++)
                {
                    float wz = (py + 0.5f) * stepMm - halfSize;
                    if (Mathf.Abs(wz - sunkenXZ.y) > outerR) continue;
                    for (int px = 0; px < size; px++)
                    {
                        float wx = (px + 0.5f) * stepMm - halfSize;
                        float dist = Vector2.Distance(new Vector2(wx, wz), sunkenXZ);
                        if (dist < innerR || dist > outerR) continue;
                        float eye = sunkenDepth[py * size + px].x;
                        if (eye <= 0f) continue;
                        sunkenAnnulusSum += cameraY - eye;
                        sunkenAnnulusCount++;
                    }
                }
                Require(sunkenAnnulusCount > 0, "沈降気泡削り検証の周辺アニュラス標本が0件です。");
                float sunkenAnnulusMeanY = (float)(sunkenAnnulusSum / sunkenAnnulusCount);
                float sunkenDrop = sunkenAnnulusMeanY - sunkenCenterY;
                Require(sunkenDrop >= sunkenMarginMm,
                    $"沈降気泡直上の表面凹みが不足しています（drop={sunkenDrop:F3}mm < {sunkenMarginMm:F3}mm, center={sunkenCenterY:F3}, annulus={sunkenAnnulusMeanY:F3}）。");

                // 4) 製品柄（FormedTop 有効・r<10mm の陸）でも気泡ピットが上面に現れ、非削り領域やフェード中も破綻しない。
                var head = WaxStampHead.LoadSnowflake(out generatedHead);
                fluid.SetStampMode(WaxStampMode.Product, head);
                float stoppedHeight = fluid.Step(true, WaxFluidSimulation.RimPressGap, 0f);
                fluid.EvaluateProductForming(stoppedHeight);
                Require(fluid.FormedStamp != null, "製品柄ピット検証用の FormedStamp を生成できません。");
                density.FormedStampBlendOverride = 1f;

                Vector2 formedLandXZ = Vector2.zero;
                bool foundLand = false;
                for (float r = 2f; r <= 7.5f && !foundLand; r += 0.5f)
                {
                    for (int deg = 0; deg < 360; deg += 30)
                    {
                        float rad = deg * Mathf.Deg2Rad;
                        var candidate = new Vector2(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r);
                        if (WaxStampHeightfield.Sample(head.Heightfield, candidate) <= 0.02f
                            && WaxStampHeightfield.Sample(fluid.FormedStamp.LocalFill, candidate) > 0.05f)
                        {
                            formedLandXZ = candidate;
                            foundLand = true;
                            break;
                        }
                    }
                }
                Require(foundLand, "製品柄 r<10mm 内の陸テスト位置を特定できません。");
                Vector2 formedFarXZ = -formedLandXZ;

                fluid.Bubbles.SetData(empty);
                Vector2[] formedBareDepth = CaptureDepth();
                Require(SampleHeight(formedBareDepth, formedLandXZ, out float bareFormedY),
                    "製品柄基準面の陸深度を取得できません。");
                Require(SampleHeight(formedBareDepth, formedFarXZ, out float bareFarY),
                    "製品柄基準面の遠方深度を取得できません。");

                var formedBubbles = new WaxBubble[WaxFluidSimulation.BubbleCapacity];
                formedBubbles[0] = new WaxBubble
                {
                    PositionRadius = new Vector4(formedLandXZ.x, bareFormedY - 0.15f, formedLandXZ.y, bubbleRadius),
                    OffsetHost = new Vector4(0f, 0f, 0f, -1f),
                    State = new Vector4(2f, 1f, 0f, 1f)
                };
                fluid.Bubbles.SetData(formedBubbles);
                Vector2[] formedPitDepth = CaptureDepth();
                Require(SampleHeight(formedPitDepth, formedLandXZ, out float formedPitY) && formedPitY > 0.35f,
                    $"製品柄 r<10mm 陸の気泡削りで中央が底抜けまたは未描画です（formedPitY={formedPitY:F3}）。");
                float formedPitDrop = bareFormedY - formedPitY;
                Require(formedPitDrop >= marginMm,
                    $"製品柄 r<10mm 陸の気泡直上で表面凹みが不足しています（drop={formedPitDrop:F3}mm < {marginMm:F3}mm, bare={bareFormedY:F3}, pit={formedPitY:F3}）。");
                Require(SampleHeight(formedPitDepth, formedFarXZ, out float pitFarY) && Mathf.Abs(pitFarY - bareFarY) < 0.005f,
                    $"製品柄の非削り領域が気泡削りで変化しました（bare={bareFarY:F4}, after={pitFarY:F4}）。");

                density.FormedStampBlendOverride = 0.5f;
                fluid.Bubbles.SetData(empty);
                Vector2[] blendBareDepth = CaptureDepth();
                Require(SampleHeight(blendBareDepth, formedLandXZ, out float blendBareY),
                    "製品柄フェード中の陸深度を取得できません。");
                fluid.Bubbles.SetData(formedBubbles);
                Vector2[] blendPitDepth = CaptureDepth();
                Require(SampleHeight(blendPitDepth, formedLandXZ, out float blendPitY) && blendPitY > 0.35f,
                    $"製品柄フェード中の気泡削りで底抜けまたは未描画です（blendPitY={blendPitY:F3}）。");
                float blendPitDrop = blendBareY - blendPitY;
                Require(blendPitDrop >= marginMm,
                    $"製品柄フェード中の気泡凹みが不足しています（drop={blendPitDrop:F3}mm < {marginMm:F3}mm, bare={blendBareY:F3}, pit={blendPitY:F3}）。");
                density.FormedStampBlendOverride = null;

                Debug.Log($"[06-2] 気泡削り PASS: 中央凹み={pitDrop:F3}mm（基準≥{marginMm:F2}mm）, "
                    + $"外周欠け={rimInwardNotch:F3}mm, 外周低下={rimHeightDrop:F3}mm, "
                    + $"沈降凹み={sunkenDrop:F3}mm（基準≥{sunkenMarginMm:F2}mm）, "
                    + $"製品柄陸凹み={formedPitDrop:F3}mm（フェード0.5={blendPitDrop:F3}mm, r={formedLandXZ.magnitude:F2}mm）");
                fluid.Bubbles.SetData(empty);
            }
            finally
            {
                fluid.SetStampMode(WaxStampMode.Groove, null);
                WaxStampHead.DestroyGenerated(generatedHead);
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static WaxBubble[] EmitControlled(WaxFluidSimulation fluid, int seed, float speed)
        {
            // SpoonPoint はスプーンローカル座標。粒子配置は世界座標へ変換し、SetStirrer にはローカルのまま渡す。
            Vector4 local = SpoonPoint(fluid, 8f);
            Vector3 world = fluid.SpoonToWorld.MultiplyPoint3x4(new Vector3(local.x, local.y, local.z));
            Vector4 point = new Vector4(world.x, world.y, world.z, local.w);
            Prepare(fluid, new[] { point });
            fluid.SetBubbleSeed(seed);
            for (int step = 0; step < 120; step++)
            {
                // 同じ接触位置と液体温度を保ち、発生率への速さの寄与だけを比較する。
                fluid.Positions.SetData(new[] { point });
                fluid.ThermalState.SetData(new[] { new Vector4(80f, 0f, 0f, 0f) });
                fluid.SetStirrer(true, local, Vector3.forward * speed);
                fluid.Step(false, 28f, 0f);
            }
            fluid.ReadBubbles();
            foreach (WaxBubble bubble in fluid.BubbleSamples)
                if (bubble.Phase != 0) Require(bubble.State.w == 1f, "撹拌由来の発生源が記録されません。");
            return (WaxBubble[])fluid.BubbleSamples.Clone();
        }

        private static void CheckAdvectionAndEscape(WaxFluidSimulation fluid)
        {
            var points = new[] { new Vector4(6f, 8f, 0f, 1f), new Vector4(6f, 9.12f, 0f, 1f) };
            Prepare(fluid, points);
            Seed(fluid, 17, 0, new Vector3(0f, 0.7f, 0f), 0.3f);
            fluid.Step(false, 28f, 0f);
            fluid.ReadBubbles();
            WaxBubble moved = fluid.BubbleSamples[17];
            Vector4 advected = Positions(fluid)[0];
            Require(moved.Host == 1 && moved.PositionRadius.y > advected.y + 0.7f
                && moved.PositionRadius.y < advected.y + 0.71f
                && moved.PositionRadius.x == advected.x && moved.PositionRadius.z == advected.z,
                "気泡が蝋の変位に追従して浮上し、連続した位置で上の蝋粒子に追従先を移せません。"); // 仮の浮上上限0.01mm/ステップ。
            CheckTotals(fluid, 2, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits) + WaxParticleColor.GoldUnits);

            Prepare(fluid, new[] { new Vector4(6f, WaxFluidSimulation.ParticleRadius, 0f, 1f) });
            Seed(fluid, 17, 0, Vector3.up * 0.4f, 0.3f);
            Steps(fluid, 120);
            fluid.ReadBubbles();
            Require(fluid.EscapedBubbleCount == 1 && fluid.BubbleSamples[17].Phase == 3,
                "液体表面に出た気泡が抜けません。");
            Vector4 escaped = fluid.BubbleSamples[17].PositionRadius;
            Steps(fluid, 120);
            fluid.ReadBubbles();
            Same(escaped, fluid.BubbleSamples[17].PositionRadius, "抜けた気泡の記録位置・大きさが変わりました。");
            CheckTotals(fluid, 1, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits));

            var contact = new[] { new Vector4(6f, 2.3f - WaxFluidSimulation.ParticleRadius, 0f, 1f) };
            Prepare(fluid, contact);
            Seed(fluid, 17, 0, Vector3.up * 0.23f, 0.3f);
            for (int step = 0; step < 120; step++)
            {
                fluid.Positions.SetData(contact);
                fluid.ThermalState.SetData(new[] { new Vector4(80f, 1f, 0f, 0f) });
                fluid.Step(true, 2.3f, 0f);
            }
            fluid.ReadBubbles();
            Require(fluid.BubbleSamples[17].Phase == 1 && fluid.BubbleSamples[17].PositionRadius.y + 0.3f <= 2.301f,
                "ヘッドを通り抜けて気泡が外気に抜けました。");
        }

        private static void CheckHeadContainment(WaxFluidSimulation fluid)
        {
            const float tolerance = 0.001f; // mm
            const float waxRadius = WaxFluidSimulation.ParticleRadius;
            const float headRadius = WaxFluidSimulation.StampRadius;
            var sites = new[] {
                new Vector2(-6f, -6f), new Vector2(0f, 0f), new Vector2(1.22f, 4f),
                new Vector2(headRadius + 0.1f, 0f), new Vector2(6f, 0f), new Vector2(headRadius + 4f, 0f)
            };
            int freeSurface = sites.Length - 1;
            bool allPass = true;
            Debug.Log("[06-2] PASS 条件（各シード） ヘッド侵入・蝋の外・脱出が各0個、ヘッド下に移動4個・固化1個を保持、"
                + "自由表面で1個終了。小穴の生成数は計測対象外（気泡の記録は蝋表面を変更しない）。");
            for (int seed = FirstSeed; seed < FirstSeed + SeedCount; seed++)
            {
                var random = new System.Random(seed);
                float tilt = (seed == FirstSeed ? 0f : seed % 2 == 0 ? 8f : -8f) * Mathf.Deg2Rad;
                float slope = Mathf.Tan(tilt);
                float offset = seed % 2 == 0 ? 2f : -4f;
                float height = WaxFluidSimulation.ReferencePressGap + Mathf.Abs(slope) * (headRadius + waxRadius);
                var points = new Vector4[sites.Length];
                var thermal = new Vector4[sites.Length];
                for (int i = 0; i < sites.Length; i++)
                {
                    Vector2 site = sites[i];
                    float face = height + slope * site.x;
                    if (i == 1 || i == 2) face += WaxFluidSimulation.GrooveDepth;
                    float y = i >= 4 ? waxRadius : face - waxRadius;
                    points[i] = new Vector4(site.x + offset, y, site.y, 1f);
                    thermal[i] = new Vector4(i == 0 ? 25f : 80f, 1f, i == 0 ? 1f : 0f, 0f);
                }
                Prepare(fluid, points);
                fluid.SetBubbleSeed(seed);
                fluid.SetGrooveWidth(WaxFluidSimulation.DefaultGrooveWidth);
                for (int i = 0; i < sites.Length; i++)
                {
                    float radius = Mathf.Lerp(0.42f, WaxFluidSimulation.BubbleMaximumRadius, (float)random.NextDouble());
                    // Contact in the flat, groove, groove wall and rim cases. Also probe a
                    // detached rise candidate under the head and an exposed surface beyond it.
                    var displacement = new Vector3(i == 2 ? 0.16f : 0f, i == 4 ? 0.85f : 0.25f, 0f);
                    Seed(fluid, i, i, displacement, radius, clear: i == 0);
                }

                var throughHead = new bool[sites.Length];
                var outsideWax = new bool[sites.Length];
                var escaped = new bool[sites.Length];
                var wax = new Vector4[sites.Length];
                float currentHeight = height + 0.5f;
                bool surfaceEnded = false;
                for (int step = 0; step < 120; step++)
                {
                    currentHeight = Mathf.MoveTowards(currentHeight, height, 22f * WaxFluidSimulation.StepSeconds);
                    fluid.Positions.SetData(points);
                    fluid.ThermalState.SetData(thermal);
                    fluid.Step(true, currentHeight, tilt, offset);
                    fluid.ReadBubbles();
                    fluid.Positions.GetData(wax, 0, 0, wax.Length);
                    for (int i = 0; i < sites.Length; i++)
                    {
                        WaxBubble bubble = fluid.BubbleSamples[i];
                        if (bubble.Phase == 0) continue;
                        Vector4 sphere = bubble.PositionRadius;
                        float radius = sphere.w;
                        float localX = sphere.x - offset;
                        float radialDistance = new Vector2(localX, sphere.z).magnitude;
                        bool underHead = radialDistance < headRadius + radius - tolerance;
                        bool inGroove = Mathf.Abs(localX) + radius <= fluid.GrooveWidth * 0.5f + tolerance
                            && radialDistance + radius <= headRadius + tolerance;
                        float ceiling = currentHeight + slope * localX + (inGroove ? WaxFluidSimulation.GrooveDepth : 0f);
                        throughHead[i] |= underHead && sphere.y + radius * Mathf.Sqrt(1f + slope * slope) > ceiling + tolerance;
                        float waxEnvelope = waxRadius + tolerance;
                        bool nearWax = wax.Any(p => ((Vector3)p - (Vector3)sphere).sqrMagnitude <= waxEnvelope * waxEnvelope);
                        outsideWax[i] |= !nearWax;
                        if (bubble.Phase != 3) continue;
                        bool atFreeSurface = i == freeSurface && !underHead && nearWax
                            && sphere.y + radius >= wax[i].y + waxRadius - tolerance;
                        surfaceEnded |= atFreeSurface;
                        escaped[i] |= !atFreeSurface;
                    }
                }
                int retained = fluid.BubbleSamples.Take(freeSurface).Count(bubble => bubble.Phase == 1 || bubble.Phase == 2);
                int blockedViolations = throughHead.Count(value => value);
                int outsideViolations = outsideWax.Count(value => value);
                int escapeViolations = 0;
                for (int i = 0; i < sites.Length; i++)
                    if (escaped[i] || throughHead[i] || outsideWax[i]) escapeViolations++;
                bool pass = blockedViolations == 0 && outsideViolations == 0 && escapeViolations == 0
                    && retained == freeSurface && fluid.MobileBubbleCount == 4 && fluid.FrozenBubbleCount == 1
                    && fluid.EscapedBubbleCount == 1 && surfaceEnded;
                Debug.Log($"[06-2] seed={seed} ヘッド侵入={blockedViolations} 蝋の外={outsideViolations} "
                    + $"脱出={escapeViolations} 保持={retained}（移動={fluid.MobileBubbleCount} 固化={fluid.FrozenBubbleCount}） "
                    + $"自由表面で終了={(surfaceEnded ? 1 : 0)} {(pass ? "PASS" : "FAIL")}");
                allPass &= pass;
            }
            fluid.SetBubbleSeed(FirstSeed);
            Require(allPass, "06-2 ヘッド下の気泡保持が合格条件を満たしません。シード別のログを確認してください。");
        }

        private static void CheckPartialPour(WaxFluidSimulation fluid)
        {
            // スプーン内の粒子0を除去すると、注いだ粒子1は粒子0へ詰め直される。
            var points = new[] { SpoonPoint(fluid, 0f), SpoonPoint(fluid, -WaxFluidSimulation.SpoonRadius + fluid.CollisionRadius + 0.01f) };
            Prepare(fluid, points);
            Seed(fluid, 42, 1, Vector3.zero, WaxFluidSimulation.BubbleMinimumRadius);
            Seed(fluid, 43, 0, Vector3.zero, WaxFluidSimulation.BubbleMinimumRadius, false);
            Vector4 before = Snapshot(fluid)[42].PositionRadius;
            // 実装は M1 × inverse(M0) の相対行列で動かす。期待値も旧姿勢を保存して相対行列で計算する（旧姿勢は +3mm オフセットを含み単位行列ではない）。
            Matrix4x4 beforePose = fluid.SpoonToWorld;
            fluid.SetSpoonPose(75f, 0f);
            WaxBubble transformed = Snapshot(fluid)[42];
            Vector3 expected = (fluid.SpoonToWorld * beforePose.inverse).MultiplyPoint3x4(before);
            Require(Vector3.Distance(expected, transformed.PositionRadius) < 0.001f,
                "スプーンの剛体移動に気泡が追従しません。");
            Steps(fluid, 30);
            WaxBubble poured = Snapshot(fluid)[42];
            Require(fluid.ReadPouredCount() == 1 && poured.Poured && poured.Phase == 1,
                "スプーンから注いだ後に同じ気泡を追跡できません。");
            Vector4 pouredPosition = poured.PositionRadius;
            fluid.SetSpoonPose(0f, 4f);
            Same(pouredPosition, Snapshot(fluid)[42].PositionRadius, "スプーンを動かすと注いだ気泡も移動しました。");
            Require(fluid.CapturePouredWax(), "部分注ぎの保存に失敗しました。");
            fluid.Reset();
            WaxBubble captured = Snapshot(fluid)[42];
            Same(pouredPosition, captured.PositionRadius, "押印への切替で気泡の位置または大きさが変わりました。");
            Require(captured.Host == 0 && captured.Poured && fluid.BubbleSamples[43].Phase == 0,
                "気泡の追従先の詰め直し、またはスプーン内の気泡の除外に失敗しました。");
            CheckTotals(fluid, 1, WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits));
            Steps(fluid, 120, true);
            fluid.Reset();
            Same(pouredPosition, Snapshot(fluid)[42].PositionRadius, "再実行で気泡を同じ初期状態に戻せません。");
            fluid.ResetMelting();
            Require(fluid.BornBubbleCount == 0, "空のスプーンに前回の気泡が残っています。");
        }

        private static void CheckFrozenAndRemelt(WaxFluidSimulation fluid)
        {
            Prepare(fluid, new[] { new Vector4(6f, WaxFluidSimulation.ParticleRadius, 0f, 1f) }, 25f);
            Seed(fluid, 12, 0, Vector3.up * 0.1f, 0.3f);
            fluid.Step(true, 2.3f, 0f);
            WaxBubble frozen = Snapshot(fluid)[12];
            Require(frozen.Phase == 2 && fluid.FrozenPouredBubbleCount == 1, "冷えた印影に気泡が残りません。");
            fluid.Step(true, 3f, 0f, 0f, true);
            Steps(fluid, 240);
            WaxBubble retained = Snapshot(fluid)[12];
            Same(frozen.PositionRadius, retained.PositionRadius, "固化残留した気泡の位置・直径が離型後に変わりました。");
            fluid.SetReheating(1);
            Steps(fluid, 240);
            WaxBubble remelted = Snapshot(fluid)[12];
            Require(remelted.Phase != 2 && remelted.PositionRadius.w == frozen.PositionRadius.w,
                "温め直しても気泡が動かないか、大きさが変わりました。");
            CheckTotals(fluid, 1, WaxColorTotals.FromUnits(WaxParticleColor.RedUnits));
        }

        private static void CheckFullBatch(WaxFluidSimulation fluid)
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "ビーズ検証用シェーダーが見つかりません。");
            var parent = new GameObject("06-2 気泡検証用") { hideFlags = HideFlags.HideAndDontSave };
            fluid.SetBubbleGateBypass(true);
            try
            {
                fluid.ResetMelting();
                using var stage = new WaxMeltingStage(parent.transform, lit, fluid);
                CheckBeforePourBaseline(fluid, stage);
                // まれな発生なので単一シードに依存しない。注ぎと固化残留を同じ仕込みで確認する。
                bool retained = false;
                for (int i = 0; i < SeedCount && !retained; i++)
                {
                    var counts = MeasureFullBatch(fluid, stage, FirstSeed + i, FullBatchStirringSteps);
                    retained = counts.poured > 0 && counts.frozen > 0;
                }
                Require(retained, $"既定率の{SeedCount}シードで、注いだ気泡が固化残留する仕込みがありません。");
            }
            finally
            {
                fluid.SetBubbleGateBypass(false);
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/14 注いだ後の表面の気泡数")]
        public static void RunSurfaceBubbleCounts()
        {
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(LoadShaders());
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "ビーズ検証用シェーダーが見つかりません。");
            using var stage = new WaxMeltingStage(null, lit, fluid);
            CheckSurfaceMeasurement();
            Debug.Log("[14] Runny 1.5g、80℃、3rad/s、75°。born=注ぎ前の発生、poured=注ぎ後（脱出込み）、"
                + "frozen=冷却後の固化残留(a)、surface=そのうち近傍1.5mmの最高粒子から上下0.75mm以内(b)。");
            int[] stirringSteps = { 0, FullBatchStirringSteps, Mathf.RoundToInt(10f / WaxFluidSimulation.StepSeconds) };
            int completed = 0;
            bool pass = false;
            fluid.SetBubbleGateBypass(true);
            try
            {
                foreach (bool previous in new[] { true, false })
                {
                    if (previous) fluid.SetBubbleEmissionRates(0.12f * 0.30f, 0.018f * 0.30f);
                    else fluid.SetFurnace(WaxFurnace.Candle);
                    foreach (int steps in stirringSteps)
                    {
                        float seconds = steps * WaxFluidSimulation.StepSeconds;
                        string label = $"[14] ろうそく炉 {(previous ? "変更前" : "変更後")} 攪拌{seconds}秒";
                        var counts = new (int born, int poured, int frozen, int surface)[SeedCount];
                        for (int i = 0; i < SeedCount; i++)
                        {
                            string trial = $"{label} seed={FirstSeed + i}";
                            if (!Application.isBatchMode && EditorUtility.DisplayCancelableProgressBar(
                                "14 注いだ後の表面の気泡数", trial, completed / (2f * stirringSteps.Length * SeedCount)))
                            {
                                Debug.Log($"[14] 計測を中断しました。完了 {completed} 試行。");
                                return;
                            }
                            var c = MeasureFullBatch(fluid, stage, FirstSeed + i, steps);
                            counts[i] = c;
                            completed++;
                            Debug.Log($"{trial} born={c.born} poured={c.poured} frozen={c.frozen} surface={c.surface}");
                        }
                        double surface = counts.Average(c => c.surface);
                        string result = "比較用";
                        if (!previous && steps == FullBatchStirringSteps)
                        {
                            pass = surface > 0 && surface <= 2;
                            result = $"0 < surface平均 ≤ 2 {(pass ? "PASS" : "FAIL")}";
                        }
                        Debug.Log($"{label} {SeedCount}シード平均 born={counts.Average(c => c.born):F3} "
                            + $"poured={counts.Average(c => c.poured):F3} frozen={counts.Average(c => c.frozen):F3} "
                            + $"surface={surface:F3} {result}");
                    }
                }
            }
            finally
            {
                fluid.SetBubbleGateBypass(false);
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }
            Require(pass, "[14] 4秒攪拌の表面気泡が全シードで0個、または平均2個を超えています。");
        }

        private static void CheckSurfaceMeasurement()
        {
            WaxBubble Sample(float y, int phase = 2, bool poured = true) => new WaxBubble
            {
                PositionRadius = new Vector4(0f, y, 0f, 0.3f),
                State = new Vector4(phase, poured ? 1f : 0f, 0f, 1f)
            };
            var wax = new[] { new Vector4(0f, 1f, 0f, 1f), new Vector4(0f, 2f, 1.5f, 1f),
                new Vector4(1.1f, 4f, 1.1f, 1f) }; // 最も高い粒子は円の外。
            Require(CountSurfaceBubbles(new[] { Sample(1.25f), Sample(2.75f) }, wax) == 2
                && CountSurfaceBubbles(new[] { Sample(1.24f), Sample(2.76f), Sample(2f, 1),
                    Sample(2f, 3), Sample(2f, poured: false) }, wax) == 0
                && CountSurfaceBubbles(new[] { Sample(2f) }, Array.Empty<Vector4>()) == 0,
                "[14] 表面の範囲または固化残留の抽出が不正です。");
        }

        private static int CountSurfaceBubbles(WaxBubble[] bubbles, Vector4[] wax)
        {
            // 押印へ引き継いだ粒子だけの、冷却後・離型前のスナップショットを使う。
            const float radius = 1.5f;
            const float tolerance = 0.75f;
            int count = 0;
            foreach (WaxBubble b in bubbles)
            {
                if (b.Phase != 2 || !b.Poured) continue;
                Vector4 center = b.PositionRadius;
                float top = float.NegativeInfinity;
                foreach (Vector4 p in wax)
                {
                    float dx = p.x - center.x;
                    float dz = p.z - center.z;
                    if (dx * dx + dz * dz <= radius * radius) top = Mathf.Max(top, p.y);
                }
                if (Mathf.Abs(center.y - top) <= tolerance) count++;
            }
            return count;
        }

        private static (int born, int poured, int frozen, int surface) MeasureFullBatch(
            WaxFluidSimulation fluid, WaxMeltingStage stage, int seed, int stirringSteps)
        {
            fluid.ResetMelting();
            stage.ResetTools();
            fluid.SetBubbleSeed(seed);
            PrepareFullBatchForPour(fluid, stage, stirringSteps);
            int born = Born(CheckTotals(fluid, WaxBeadMelting.DefaultBatchParticles, WaxParticleColor.BatchColorUnits));
            fluid.SetSpoonPose(75f, 0f);
            Steps(fluid, 900);
            WaxBubble[] before = CheckTotals(fluid, WaxBeadMelting.DefaultBatchParticles, WaxParticleColor.BatchColorUnits);
            int poured = fluid.PouredBubbleCount;
            Require(fluid.BornBubbleCount < WaxFluidSimulation.BubbleCapacity, "注ぎ後の気泡が記録上限に達しました。");
            Vector4[] points = Positions(fluid);
            Vector3Int[] colors = Colors(fluid);
            WaxColorTotals pouredColor = WaxColorTotals.Zero;
            int pouredCount = 0;
            for (int i = 0; i < points.Length; i++)
                if (points[i].w >= 0.5f) { pouredCount++; pouredColor += colors[i]; }
            decimal remaining = (fluid.Count - pouredCount) * WaxBeadMelting.GramsPerParticle;
            WaxColorTotals remainingColor = WaxParticleColor.BatchColorUnits - pouredColor;
            Require(fluid.CapturePouredWax(), "気泡付きの注いだ蝋を保存できません。");
            fluid.Reset();
            WaxBubble[] captured = Snapshot(fluid);
            for (int i = 0; i < before.Length; i++)
                if (before[i].Poured && before[i].Phase != 0)
                    Same(before[i].PositionRadius, captured[i].PositionRadius, "同じ番号の気泡が押印への切替で変わりました。");
            Require(fluid.Count == pouredCount && remaining + fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m,
                "スプーン残量と注いだ量の合計が1.5gではありません。");
            CheckTotals(fluid, pouredCount, pouredColor);
            float height = 28f;
            while (height > 2.3f)
            {
                height = Mathf.MoveTowards(height, 2.3f, 22f * WaxFluidSimulation.StepSeconds);
                fluid.Step(true, height, 0f);
            }
            // 項目129bの検証上限120計算秒。既存の熱交換だけで自然に固まるまで待つ。
            for (int sample = 0; sample < WaxHeadReleaseChecks.MaximumWaitSteps / 60; sample++)
            {
                Steps(fluid, 60, true);
                fluid.ReadThermalSummary();
                if (fluid.CanReleaseHead) break;
            }
            WaxBubble[] cold = Snapshot(fluid);
            Require(fluid.CanReleaseHead, "注いだ蝋が押印後120秒以内に自然冷却で固まりません。");
            int frozen = fluid.FrozenPouredBubbleCount;
            Vector4[] coldPositions = Positions(fluid);
            Vector3Int[] coldColors = Colors(fluid);
            fluid.Step(true, 3f, 0f, 0f, true);
            Steps(fluid, 120);
            WaxBubble[] released = Snapshot(fluid);
            for (int i = 0; i < cold.Length; i++)
                if (cold[i].Phase == 2) Same(cold[i].PositionRadius, released[i].PositionRadius,
                    "固まった印影の気泡が離型後に移動または変形しました。");
            SameAll(coldPositions, Positions(fluid), "気泡のある印影が固化後に変形しました。");
            Vector3Int[] releasedColors = Colors(fluid);
            for (int i = 0; i < coldColors.Length; i++) Require(coldColors[i] == releasedColors[i], "離型後に色配置が変わりました。");
            CheckTotals(fluid, pouredCount, pouredColor);
            Require(remainingColor + fluid.ReadColorTotals() == WaxParticleColor.BatchColorUnits,
                "気泡のある試験でRGB各成分の総量が変わりました。");
            return (born, poured, frozen, CountSurfaceBubbles(cold, coldPositions));
        }

        private static void CheckBeforePourBaseline(WaxFluidSimulation fluid, WaxMeltingStage stage)
        {
            const double tolerance = WaxElectricFurnaceChecks.CandleCountTolerance;
            fluid.SetBubbleEmissionRates(WaxElectricFurnaceChecks.ReferenceStirringRate, WaxElectricFurnaceChecks.ReferencePouringRate);
            var baseline = WaxElectricFurnaceChecks.MeasureBeforePour(fluid, stage);
            fluid.SetFurnace(WaxFurnace.Candle);
            var candle = WaxElectricFurnaceChecks.MeasureBeforePour(fluid, stage);
            for (int i = 0; i < SeedCount; i++)
            {
                Debug.Log($"[06-2] seed={FirstSeed + i} 注ぎ前 14基準={baseline[i].present}（発生 {baseline[i].born}） "
                    + $"ろうそく炉={candle[i].present}（発生 {candle[i].born}）");
            }
            double baselinePresent = baseline.Average(count => count.present);
            double candlePresent = candle.Average(count => count.present);
            double baselineBorn = baseline.Average(count => count.born);
            double candleBorn = candle.Average(count => count.born);
            bool ratesMatch = fluid.EffectiveBubbleStirringRate == WaxElectricFurnaceChecks.ReferenceStirringRate
                && fluid.EffectiveBubblePouringRate == WaxElectricFurnaceChecks.ReferencePouringRate;
            bool belowCapacity = baseline.Concat(candle).All(count => count.born < WaxFluidSimulation.BubbleCapacity);
            bool pass = ratesMatch && belowCapacity && baselinePresent > 0.0
                && Math.Abs(candlePresent - baselinePresent) <= baselinePresent * tolerance
                && Math.Abs(candleBorn - baselineBorn) <= baselineBorn * tolerance;
            string result = $"[06-2] 注ぎ前の平均 14基準 {baselinePresent:F2}（発生 {baselineBorn:F2}）、"
                + $"ろうそく炉 {candlePresent:F2}（発生 {candleBorn:F2}）。"
                + $"PASS 条件 基準の残存数 > 0、残存・発生の平均差が各 {tolerance:P0} 以内、発生率一致・記録上限未満。"
                + $" 発生率一致={ratesMatch} 記録上限未満={belowCapacity} {(pass ? "PASS" : "FAIL")}";
            Debug.Log(result);
            Require(pass, result);
        }

        internal static void PrepareFullBatchForPour(WaxFluidSimulation fluid, WaxMeltingStage stage,
            int stirringSteps = FullBatchStirringSteps)
        {
            fluid.SetSpoonTemperature(FullBatchTemperature);
            for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                Require(stage.Emit(bead, 0, WaxBeadMelting.ParticlesPerBead, FullBatchTemperature), "1.5gの液体を生成できません。");
            for (int step = 0; step < stirringSteps; step++)
            {
                stage.StepStirrer(true, FullBatchStirringSpeed);
                fluid.Step(false, 28f, 0f);
            }
        }

        private static void Prepare(WaxFluidSimulation fluid, Vector4[] points, float temperature = 80f)
        {
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetSpoonTemperature(80f);
            var colors = new Vector3Int[points.Length];
            for (int i = 0; i < colors.Length; i++) colors[i] = i % 2 == 0 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
            Require(fluid.TryAppendParticles(points, points.Length, colors, temperature), "気泡の制御配置を作れません。");
            if (points[0].w >= 0.5f)
            {
                Require(fluid.CapturePouredWax(), "制御配置を押印へ引き継げません。");
                fluid.Reset();
            }
        }

        private static void Seed(WaxFluidSimulation fluid, int slot, int host, Vector3 offset, float radius, bool clear = true)
        {
            var data = clear ? new WaxBubble[WaxFluidSimulation.BubbleCapacity] : Snapshot(fluid);
            Vector4 point = Positions(fluid)[host];
            Vector3 position = (Vector3)point + offset;
            data[slot] = new WaxBubble {
                PositionRadius = new Vector4(position.x, position.y, position.z, radius),
                OffsetHost = new Vector4(offset.x, offset.y, offset.z, host),
                State = new Vector4(1f, point.w, 0f, 1f)
            };
            fluid.Bubbles.SetData(data);
        }

        private static WaxBubble[] CheckTotals(WaxFluidSimulation fluid, int count, WaxColorTotals expectedColors)
        {
            RequireTotals(fluid, count, expectedColors, "気泡の発生・移動・脱出・固化で質量または色の総量が変わりました。");
            RequireValidColors(Colors(fluid), "気泡の試験で色成分が範囲外です。");
            foreach (Vector4 p in Positions(fluid))
                Require(!float.IsNaN(p.sqrMagnitude) && !float.IsInfinity(p.sqrMagnitude)
                    && p.y >= WaxFluidSimulation.ParticleRadius - 0.001f, "気泡の試験で非数または床抜けがあります。");
            WaxBubble[] bubbles = Snapshot(fluid);
            foreach (WaxBubble b in bubbles)
                if (b.Phase != 0)
                    Require(!float.IsNaN(b.PositionRadius.sqrMagnitude) && !float.IsInfinity(b.PositionRadius.sqrMagnitude)
                        && IsValidBubbleRadius(b.PositionRadius.w),
                        "気泡の位置・大きさが不正です。");
            return bubbles;
        }

        private static bool IsValidBubbleRadius(float radius) =>
            (radius >= WaxFluidSimulation.BubbleMinimumRadius && radius <= WaxFluidSimulation.BubbleMaximumRadius)
            || (radius >= WaxFluidSimulation.BubbleMegaMinimumRadius && radius <= WaxFluidSimulation.BubbleMegaMaximumRadius);

        private static int Born(WaxBubble[] bubbles)
        {
            int count = 0;
            foreach (WaxBubble bubble in bubbles) if (bubble.Phase != 0) count++;
            return count;
        }

        private static WaxBubble[] Snapshot(WaxFluidSimulation fluid)
        {
            fluid.ReadBubbles();
            return (WaxBubble[])fluid.BubbleSamples.Clone();
        }

        private static Vector3Int[] Colors(WaxFluidSimulation fluid)
        {
            var colors = new Vector3Int[fluid.Count];
            fluid.ReadParticleColors(colors, colors.Length);
            return colors;
        }

        private static void Steps(WaxFluidSimulation fluid, int count, bool stamp = false)
        {
            for (int step = 0; step < count; step++) fluid.Step(stamp, 2.3f, 0f);
        }

        private static Vector4 SpoonPoint(WaxFluidSimulation fluid, float x)
        {
            const float curvature = WaxFluidSimulation.SpoonCurvature;
            float y = WaxMeltingStage.Floor(x, 0f)
                + fluid.CollisionRadius * Mathf.Sqrt(1f + 4f * curvature * curvature * x * x);
            return new Vector4(x, y, 0f, 0f);
        }
    }

    public static class WaxElectricFurnaceChecks
    {
        private const int FirstSeed = WaxBubbleChecks.FirstSeed;
        private const int SeedCount = WaxBubbleChecks.SeedCount;
        // 項目14のろうそく炉基準。炉の選択経路を経由せずに基準を再計測する。
        internal const float ReferenceStirringRate = 0.018f * 0.30f;
        internal const float ReferencePouringRate = 0.0012f * 0.30f;
        // 近傍リストの並び順による GPU 計算のばらつきを許容する。
        internal const double CandleCountTolerance = 0.15;

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/10-1 電気炉の気泡補正")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "10-1 の検証に必要なシェーダーを使用できません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            const float expectedFactor = WaxFluidSimulation.ElectricFurnaceBubbleRateFactor;
            fluid.SetFurnace(WaxFurnace.Candle);
            bool candleRatesMatch = fluid.EffectiveBubbleStirringRate == ReferenceStirringRate
                && fluid.EffectiveBubblePouringRate == ReferencePouringRate;
            float candleGate = WaxBubbleGate.EffectiveProbability(WaxFurnace.Candle, false);
            fluid.SetFurnace(WaxFurnace.Electric);
            // 82: 電気炉の×0.70はゲート有効確率に1回だけ適用し、粒子単位発生率へは二重適用しない。
            bool electricRatesUnchanged = fluid.EffectiveBubbleStirringRate == ReferenceStirringRate
                && fluid.EffectiveBubblePouringRate == ReferencePouringRate;
            float electricGate = WaxBubbleGate.EffectiveProbability(WaxFurnace.Electric, false);
            float candleHeaterGate = WaxBubbleGate.EffectiveProbability(WaxFurnace.Candle, true);
            float electricHeaterGate = WaxBubbleGate.EffectiveProbability(WaxFurnace.Electric, true);
            double ratioNoHeater = electricGate / candleGate;
            double ratioWithHeater = electricHeaterGate / candleHeaterGate;
            bool pass = candleRatesMatch && electricRatesUnchanged
                && Math.Abs(ratioNoHeater - expectedFactor) < 1e-5
                && Math.Abs(ratioWithHeater - expectedFactor) < 1e-5;
            string result = $"[10-1/82] 電気炉ゲート補正: 通常 {candleGate:F5}→{electricGate:F5}（比 {ratioNoHeater:F3}）, "
                + $"ヒーター時 {candleHeaterGate:F5}→{electricHeaterGate:F5}（比 {ratioWithHeater:F3}）, "
                + $"粒子発生率の二重適用なし={electricRatesUnchanged} {(pass ? "PASS" : "FAIL")}";
            Require(pass, result);
            Debug.Log(result);
        }

        internal static (int present, int born)[] MeasureBeforePour(WaxFluidSimulation fluid, WaxMeltingStage stage)
        {
            var counts = new (int present, int born)[SeedCount];
            for (int i = 0; i < counts.Length; i++)
            {
                fluid.ResetMelting();
                stage.ResetTools();
                fluid.SetBubbleSeed(FirstSeed + i);
                WaxBubbleChecks.PrepareFullBatchForPour(fluid, stage);
                Require(fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m && fluid.ReadPouredCount() == 0,
                    "10-1 の注ぎ前計測には、水平なスプーン内に 1.5g の蝋が必要です。");
                fluid.ReadBubbles();
                counts[i] = (fluid.MobileBubbleCount + fluid.FrozenBubbleCount, fluid.BornBubbleCount);
            }
            return counts;
        }
    }
}
#endif
