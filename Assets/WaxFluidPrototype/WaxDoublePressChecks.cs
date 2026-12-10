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
        [MenuItem("シーリングワックス/検証/07-2 パーツを戻して二度押し")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckDoublePress(fluid);
            Debug.Log("07-2 合格：ヘッドへの固定、背景の充填、二色の接続、離型時の位置、質量・赤・金の保存。");
        }

        internal static void CheckDoublePress(WaxFluidSimulation fluid)
        {
            // 仮の制御配置。溝内の単色パーツと、輪郭外の端材を用意する。
            const float raised = 28f;
            const float firstHeight = WaxFluidDemo.AirTrialEndHeight;
            const float secondHeight = firstHeight + WaxFluidSimulation.BackingGap;
            const float spacing = WaxFluidSimulation.Spacing;
            var stock = new List<Vector4>();
            for (int y = 0; y < 3; y++)
            for (int z = -6; z <= 6; z++)
            for (int x = -1; x <= 1; x++)
                stock.Add(new Vector4(x * spacing, WaxFluidSimulation.ParticleRadius + y * spacing, z * spacing, 1f));
            stock.Add(new Vector4(4f, WaxFluidSimulation.ParticleRadius, 0f, 1f));

            var stockColors = new int[stock.Count];
            Array.Fill(stockColors, WaxParticleColor.Units);
            stockColors[stock.Count - 1] = WaxParticleColor.Units / 2;
            fluid.ResetMelting();
            fluid.SetWaxKind(WaxKind.Runny);
            Require(fluid.TryAppendParticles(stock.ToArray(), stock.Count, stockColors, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), "切り出し用の蝋を用意できません。");
            fluid.Reset();

            long originalRed = fluid.ReadColorTotals();
            Require(!fluid.TryMountPart(null, raised, secondHeight) && !fluid.TryPourBackground(0f),
                "切り出したパーツがない状態で操作できました。");
            WaxCutResult cut = fluid.CutPattern(WaxCutPattern.Groove, 0f, fluid.GrooveWidth, Array.Empty<Vector3>());
            Require(cut != null && cut.PartCount == stock.Count - 1, "溝のパーツを切り出せません。");
            Require(fluid.TryMountPart(cut, raised, secondHeight) && fluid.MountedPartCount == cut.PartCount,
                "切り出したパーツをヘッドに固定できません。");
            CheckPartPose(cut, Positions(fluid), raised - firstHeight);
            CheckConservation(fluid, stock.Count, originalRed);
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

            // 仮: 空気にしか接していない蝋も固まるよう、最大40秒分待つ。
            for (int interval = 0; interval < 80 && !fluid.CanReleaseHead; interval++)
            {
                for (int i = 0; i < 60; i++) fluid.Step(true, secondHeight, 0f);
                fluid.ReadThermalSummary();
            }
            Require(fluid.CanReleaseHead, "背景色の蝋が固まりません。");

            Vector4[] beforeRelease = Positions(fluid);
            CheckPartPose(cut, beforeRelease, WaxFluidSimulation.BackingGap);
            CheckContact(beforeRelease, cut.PartCount);
            CheckConservation(fluid, stock.Count + fluid.BackgroundCount, originalRed);
            Require(fluid.TryDetachMountedPart(), "固化した二色の蝋を離型できません。");
            AdvanceHead(fluid, ref height, raised, 22f, true); // 仮: 既存の普通の離型速度。
            SameAll(beforeRelease, Positions(fluid), "離型時にパーツまたは背景の位置が変わりました。");
            var finalColors = new int[fluid.Count];
            fluid.RedUnits.GetData(finalColors, 0, 0, fluid.Count);
            for (int i = 0; i < finalColors.Length; i++)
                Require(finalColors[i] == (i < cut.PartCount ? WaxParticleColor.Units : 0),
                    "離型後に赤と金の境目が失われました。");
            CheckConservation(fluid, stock.Count + fluid.BackgroundCount, originalRed);
        }

        private static void AdvanceHead(WaxFluidSimulation fluid, ref float height, float target, float speed, bool releasing = false)
        {
            while (height != target)
            {
                height = Mathf.MoveTowards(height, target, speed * WaxFluidSimulation.StepSeconds);
                fluid.Step(!releasing || height != target, height, 0f, releasing: releasing);
            }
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

        private static void CheckConservation(WaxFluidSimulation fluid, int expectedCount, long expectedRed)
        {
            int count = fluid.Count + fluid.OffcutCount;
            long red = fluid.ReadColorTotals() + fluid.OffcutRedUnits;
            long gold = (long)count * WaxParticleColor.Units - red;
            Require(count == expectedCount && red == expectedRed
                && gold == (long)expectedCount * WaxParticleColor.Units - expectedRed && fluid.ColorErrorUnits == 0,
                "端材を含む粒子数、赤または金の総量が変わりました。");
        }
    }
}
#endif
