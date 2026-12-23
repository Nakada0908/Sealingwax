#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxDoublePressChecks
    {
        [MenuItem("シーリングワックス/検証/過去の検証/06〜08/07-2 パーツを戻して二度押し")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckSceneDoublePress(fluid);
            CheckDoublePress(fluid);
            Debug.Log("07-2 合格：ヘッドへの固定、背景の充填、二色の接続、離型時の位置、質量・赤・金の保存。");
        }

        private static void CheckSceneDoublePress(WaxFluidSimulation fluid)
        {
            const float raised = WaxFluidDemo.RaisedStampHeight;
            const float firstHeight = WaxFluidSimulation.RimPressGap;
            const float secondHeight = firstHeight + WaxFluidSimulation.BackingGap;
            const float tolerance = 0.001f;
            const float permittedTravel = WaxFluidSimulation.Spacing + tolerance;
            const float permittedStep = WaxFluidSimulation.Spacing * 0.25f + tolerance;
            const float permittedRise = WaxFluidSimulation.Spacing * 0.125f + tolerance;
            const float sealRadius = WaxFluidSimulation.StampRadius + WaxFluidSimulation.ParticleRadius;

            // 通常シーンの初期配置と既定の蝋、水平・中央のヘッドで一度目の押印から再現する。
            fluid.Reset(usePresetAmount: true);
            float height = raised;
            AdvanceHead(fluid, ref height, firstHeight, WaxFluidDemo.DefaultPressSpeed);
            CoolUnderHead(fluid, height);
            AdvanceHead(fluid, ref height, raised, WaxFluidDemo.DefaultPressSpeed, releasing: true);
            WaxCutResult cut = fluid.CutPattern(WaxCutPattern.Groove, 0f, fluid.GrooveWidth, Array.Empty<Vector3>());
            Require(cut != null && fluid.TryMountPart(cut, raised, secondHeight) && fluid.TryPourBackground(0f),
                "通常シーンの押印から二度押しを準備できません。");

            int backgroundStart = fluid.MountedPartCount;
            var poured = new Vector4[fluid.BackgroundCount];
            var current = new Vector4[poured.Length];
            fluid.Positions.GetData(poured, 0, backgroundStart, poured.Length);
            var previous = (Vector4[])poured.Clone();
            float peakTravelSquared = 0f;
            float peakStepSquared = 0f;
            float peakRise = 0f;
            int peakEscaped = 0;
            void SampleBackground()
            {
                fluid.Positions.GetData(current, 0, backgroundStart, current.Length);
                int escaped = 0;
                for (int i = 0; i < current.Length; i++)
                {
                    Vector4 position = current[i];
                    float radiusSquared = position.x * position.x + position.z * position.z;
                    float lengthSquared = position.sqrMagnitude;
                    Require(!float.IsNaN(lengthSquared) && !float.IsInfinity(lengthSquared),
                        "背景の粒子座標に非数または無限大があります。");
                    if (radiusSquared > sealRadius * sealRadius) escaped++;
                    Vector4 travel = position - poured[i];
                    Vector4 step = position - previous[i];
                    peakTravelSquared = Mathf.Max(peakTravelSquared, travel.x * travel.x + travel.z * travel.z);
                    peakStepSquared = Mathf.Max(peakStepSquared, step.x * step.x + step.z * step.z);
                    peakRise = Mathf.Max(peakRise, step.y);
                }
                peakEscaped = Mathf.Max(peakEscaped, escaped);
                (previous, current) = (current, previous);
            }

            AdvanceHead(fluid, ref height, secondHeight, WaxFluidDemo.DoublePressSpeed, sample: SampleBackground);
            CoolUnderHead(fluid, height, SampleBackground);
            float peakTravel = Mathf.Sqrt(peakTravelSquared);
            float peakStep = Mathf.Sqrt(peakStepSquared);
            bool passed = peakTravel <= permittedTravel && peakStep <= permittedStep
                && peakRise <= permittedRise && peakEscaped == 0;
            string result = $"07-2 {(passed ? "合格" : "不合格")}（通常シーンの二度押し）"
                + $" 最大水平移動 {peakTravel:F3} / {permittedTravel:F3} mm、"
                + $"1ステップの最大水平移動 {peakStep:F3} / {permittedStep:F3} mm・"
                + $"上昇 {peakRise:F3} / {permittedRise:F3} mm、"
                + $"半径 {sealRadius:F3} mm 外の最多粒子数 {peakEscaped} / 0。";
            Require(passed, result);
            Debug.Log(result);

            Vector4[] beforeRelease = Positions(fluid);
            CheckPartPose(cut, beforeRelease, WaxFluidSimulation.BackingGap);
            Require(fluid.TryDetachMountedPart(), "通常シーンの二度押しから離型できません。");
            AdvanceHead(fluid, ref height, raised, WaxFluidDemo.DefaultPressSpeed, releasing: true);
            SameAll(beforeRelease, Positions(fluid), "通常シーンの二度押しの離型で粒子が動きました。");
        }

        internal static void CheckDoublePress(WaxFluidSimulation fluid)
        {
            // 仮の制御配置。溝内の単色パーツと、輪郭外の端材を用意する。
            const float raised = WaxFluidDemo.RaisedStampHeight;
            const float firstHeight = WaxFluidDemo.AirTrialEndHeight;
            const float secondHeight = firstHeight + WaxFluidSimulation.BackingGap;
            const float spacing = WaxFluidSimulation.Spacing;
            var stock = new List<Vector4>();
            for (int y = 0; y < 3; y++)
            for (int z = -6; z <= 6; z++)
            for (int x = -1; x <= 1; x++)
                stock.Add(new Vector4(x * spacing, WaxFluidSimulation.ParticleRadius + y * spacing, z * spacing, 1f));
            stock.Add(new Vector4(4f, WaxFluidSimulation.ParticleRadius, 0f, 1f));

            var stockColors = new Vector3Int[stock.Count];
            Array.Fill(stockColors, WaxParticleColor.RedUnits);
            stockColors[stock.Count - 1] = WaxParticleColor.GoldUnits;
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            Require(fluid.TryAppendParticles(stock.ToArray(), stock.Count, stockColors, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), "切り出し用の蝋を用意できません。");
            fluid.Reset();

            WaxColorTotals originalColor = fluid.ReadColorTotals();
            Vector3Int backgroundColor = WaxParticleColor.PaletteUnits(WaxParticleColor.FarthestPaletteIndex(WaxParticleColor.Red));
            Require(!fluid.TryMountPart(null, raised, secondHeight) && !fluid.TryPourBackground(0f),
                "切り出したパーツがない状態で操作できました。");
            WaxCutResult cut = fluid.CutPattern(WaxCutPattern.Groove, 0f, fluid.GrooveWidth, Array.Empty<Vector3>());
            Require(cut != null && cut.PartCount == stock.Count - 1, "溝のパーツを切り出せません。");
            Require(fluid.TryMountPart(cut, raised, secondHeight) && fluid.MountedPartCount == cut.PartCount,
                "切り出したパーツをヘッドに固定できません。");
            CheckPartPose(cut, Positions(fluid), raised - firstHeight);
            CheckConservation(fluid, stock.Count, originalColor);
            Require(fluid.TryPourBackground(0f) && !fluid.TryPourBackground(0f), "背景を一度だけ注げません。");
            Require(!fluid.TryDetachMountedPart(), "背景が液体のまま離型できました。");

            float height = raised;
            Vector4[] beforePress = Positions(fluid);
            AdvanceHead(fluid, ref height, raised - WaxFluidDemo.DoublePressSpeed * WaxFluidSimulation.StepSeconds,
                WaxFluidDemo.DoublePressSpeed);
            Vector4[] afterFirstStep = Positions(fluid);
            CheckPartPose(cut, afterFirstStep, height - firstHeight);
            // 最初のステップではヘッド・パーツと離れている。注いだ蝋の急な横移動を検出する。
            float maxInitialTravel = spacing * 0.25f;
            for (int i = cut.PartCount; i < afterFirstStep.Length; i++)
            {
                Vector4 displacement = afterFirstStep[i] - beforePress[i];
                Require(displacement.x * displacement.x + displacement.z * displacement.z
                    <= maxInitialTravel * maxInitialTravel, "背景色の蝋が最初のステップで急に横へ動きました。");
            }
            AdvanceHead(fluid, ref height, (raised + secondHeight) * 0.5f, WaxFluidDemo.DoublePressSpeed);
            CheckPartPose(cut, Positions(fluid), height - firstHeight);
            AdvanceHead(fluid, ref height, secondHeight, WaxFluidDemo.DoublePressSpeed);
            CheckPartPose(cut, Positions(fluid), WaxFluidSimulation.BackingGap);

            CoolUnderHead(fluid, secondHeight);

            Vector4[] beforeRelease = Positions(fluid);
            CheckPartPose(cut, beforeRelease, WaxFluidSimulation.BackingGap);
            CheckContact(beforeRelease, cut.PartCount);
            WaxColorTotals expectedWithBackground = originalColor + WaxColorTotals.FromUnits(backgroundColor, fluid.BackgroundCount);
            CheckConservation(fluid, stock.Count + fluid.BackgroundCount, expectedWithBackground);
            Require(fluid.TryDetachMountedPart(), "固化した二色の蝋を離型できません。");
            AdvanceHead(fluid, ref height, raised, WaxFluidDemo.DefaultPressSpeed, releasing: true);
            SameAll(beforeRelease, Positions(fluid), "離型時にパーツまたは背景の位置が変わりました。");
            var finalColors = new Vector3Int[fluid.Count];
            fluid.ReadParticleColors(finalColors, fluid.Count);
            for (int i = 0; i < finalColors.Length; i++)
                Require(finalColors[i] == (i < cut.PartCount ? WaxParticleColor.RedUnits : backgroundColor),
                    "離型後にパーツ色と背景色の境目が失われました。");
            CheckConservation(fluid, stock.Count + fluid.BackgroundCount, expectedWithBackground);
        }

        private static void AdvanceHead(WaxFluidSimulation fluid, ref float height, float target, float speed,
            bool releasing = false, Action sample = null)
        {
            while (height != target)
            {
                height = Mathf.MoveTowards(height, target, speed * WaxFluidSimulation.StepSeconds);
                fluid.Step(height < WaxFluidDemo.RaisedStampHeight, height, 0f, releasing: releasing);
                sample?.Invoke();
            }
        }

        private static void CoolUnderHead(WaxFluidSimulation fluid, float height, Action sample = null)
        {
            fluid.ReadThermalSummary();
            // 項目129b: 空気にしか接していない蝋も固まるよう、検証上限120秒まで待つ。
            for (int interval = 0; interval < WaxHeadReleaseChecks.MaximumWaitSteps / 60 && !fluid.CanReleaseHead; interval++)
            {
                for (int i = 0; i < 60; i++)
                {
                    fluid.Step(true, height, 0f);
                    sample?.Invoke();
                }
                fluid.ReadThermalSummary();
            }
            Require(fluid.CanReleaseHead, "ヘッドの下の蝋が固まりません。");
        }

        private static void CheckPartPose(WaxCutResult cut, Vector4[] positions, float lift)
        {
            int mountedIndex = 0;
            for (int i = 0; i < cut.InPart.Length; i++)
            {
                if (!cut.InPart[i]) continue;
                Vector4 expected = cut.Positions[i];
                expected.y += lift;
                // 仮: 固定ステップで鉛直移動を足し合わせた際の丸め誤差のみ許す。
                Require((expected - positions[mountedIndex++]).sqrMagnitude < 0.001f * 0.001f,
                    "パーツのヘッドに対する位置が変わりました。");
            }
        }

        private static void CheckContact(Vector4[] positions, int partCount)
        {
            // 仮: 描画球が接する距離でつなぐ。パーツから両側の背景まで同じ連結成分にあることを調べる。
            float diameter = 2f * WaxFluidDemo.VisualRadius;
            var reached = new bool[positions.Length];
            var queue = new Queue<int>();
            reached[0] = true;
            queue.Enqueue(0);
            int partReached = 0;
            int left = 0;
            int right = 0;
            while (queue.Count > 0)
            {
                int current = queue.Dequeue();
                if (current < partCount) partReached++;
                else if (positions[current].x < -WaxFluidSimulation.DefaultGrooveWidth * 0.5f) left++;
                else if (positions[current].x > WaxFluidSimulation.DefaultGrooveWidth * 0.5f) right++;

                for (int i = 0; i < positions.Length; i++)
                {
                    if (reached[i] || (positions[i] - positions[current]).sqrMagnitude > diameter * diameter) continue;
                    reached[i] = true;
                    queue.Enqueue(i);
                }
            }
            Require(partReached == partCount && left > 0 && right > 0,
                "背景色の蝋がパーツの両側につながっていません。");
        }

        private static void CheckConservation(WaxFluidSimulation fluid, int expectedCount, WaxColorTotals expectedColor)
        {
            int count = fluid.Count + fluid.OffcutCount;
            WaxColorTotals color = fluid.ReadColorTotals() + fluid.OffcutColorUnits;
            Require(count == expectedCount && color == expectedColor && fluid.ColorErrorUnits.IsZero,
                "端材を含む粒子数またはRGB各成分の総量が変わりました。");
        }
    }
}
#endif
