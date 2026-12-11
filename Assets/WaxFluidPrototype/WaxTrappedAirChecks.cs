#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxTrappedAirChecks
    {
        [MenuItem("シーリングワックス/検証/06-1 溝に閉じ込められる空気")]
        public static void Run()
        {
            CheckTrappedAir();
            WaxHeadReleaseChecks.Run(); // 03-1～05-3 の既存回帰検証。
            Debug.Log("06-1 溝に閉じ込められる空気の検証に合格しました。下面の封止、開放端・閉塞端、途中の逃げ道、床による封止、再開放、位置・体積、同量押印の有効充填差と区画の欠け、質量・色の保存、リセット、および既存の検証を確認済み。描画・操作はPCのUnityでも確認してください。");
        }

        internal static void CheckTrappedAir()
        {
            CheckConnectivity();
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using (var fluid = new WaxFluidSimulation())
            {
                fluid.Initialize(shader);
                float openFill = ComparePress(fluid, false);
                float closedFill = ComparePress(fluid, true);
                Debug.Log($"06-1 同量押印・仮：開放 {openFill:P1}／閉塞 {closedFill:P1}。ともに1.5g・赤0.6g・金0.9g。欠けは充填表示に反映する方式です。");
                // 仮の合格値: 開放は95%以上、閉塞では20ポイント以上低くなること。
                Require(openFill >= 0.95f, $"開放試験の十分量で溝が埋まりません（{openFill:P1}）。");
                Require(closedFill <= openFill - 0.2f, $"同じ量の閉塞試験で欠けが増えません（開放{openFill:P1}／閉塞{closedFill:P1}）。");
                fluid.SetClosedGrooveEnds(false);
                fluid.ResetMelting();
                Require(!fluid.TrappedAir.HasSample && fluid.TrappedAir.AirVolume == 0f && !fluid.IsTrappedAirTrial,
                    "溶かす試験に閉じ込め空気や比較試験の履歴が残っています。");
            }
        }

        private static void CheckConnectivity()
        {
            foreach (float width in new[] { 3f, 1.5f, 1f })
            foreach (float degrees in new[] { -10f, 0f, 10f })
            {
                var air = new WaxTrappedAir();
                float height = WaxFluidDemo.AirTrialEndHeight;
                float tilt = degrees * Mathf.Deg2Rad;
                // 仮: 位置ずらし4 mmでもヘッド局所座標で位置・体積を検出する。
                const float offset = 4f;
                air.Sample(Array.Empty<Vector4>(), width, true, height, tilt, offset);
                Require(air.AirVolume == 0f, "両端を塞いだだけで、開いた下面から空気が逃げません。");
                var seal = new List<Vector4>();
                var full = new List<Vector4>();
                var vented = new List<Vector4>();
                for (int i = 0; i < air.SampleCount; i++)
                {
                    Vector3 point = air.LocalPoint(i);
                    full.Add(World(point, height, tilt, offset));
                    if (point.y > WaxFluidSimulation.GrooveDepth * 0.5f) continue;
                    point.y = -WaxFluidSimulation.Spacing * 0.5f;
                    Vector4 mouth = World(point, height, tilt, offset);
                    seal.Add(mouth);
                    // 仮: 中央の3粒子間隔幅を開ける。両端が閉じても下面の1か所から排気できる。
                    if (Mathf.Abs(point.z) > WaxFluidSimulation.Spacing * 1.5f) vented.Add(mouth);
                }
                Vector4[] mouthSeal = seal.ToArray();
                air.Sample(mouthSeal, width, false, height, tilt, offset);
                Require(air.AirVolume == 0f, "開放端から外気に到達できません。");
                Vector4[] mouthVent = vented.ToArray();
                air.Sample(mouthVent, width, true, height, tilt, offset);
                Require(air.AirVolume == 0f, "中央に残した逃げ道が到達可能性に反映されません。");
                air.Sample(mouthSeal, width, true, height, tilt, offset);
                Require(air.AirVolume > 0f && air.AirVolume <= air.TotalVolume
                    && air.AirLocalCenter.y > WaxFluidSimulation.GrooveDepth * 0.5f,
                    "閉じ込め空気の位置・体積が天井側に得られません。");
                float retainedVolume = air.AirVolume;
                full.AddRange(seal);
                Vector4[] filled = full.ToArray();
                air.Sample(filled, width, true, height, tilt, offset);
                Require(air.RawFillFraction == 1f && air.FillFraction < 1f && air.AirVolume == retainedVolume,
                    "後から粒子が到達すると、保持すべき空気の欠けや体積が消えます。");
                for (int section = 0; section < WaxTrappedAir.Sections; section++)
                    Require(air.SectionFill(section) < 1f && air.SectionAir(section) > 0f,
                        "天井の欠けが長手方向の区画表示に反映されません。");
                air.Sample(filled, width, false, height, tilt, offset);
                Require(air.AirVolume == 0f && air.FillFraction == 1f, "再開放しても残留空気が排気されません。");
                air.Reset();
                air.Sample(filled, width, true, height, tilt, offset);
                Require(air.AirVolume == 0f, "最初から埋まった溝に新たな気泡を作っています。");
                air.Reset();
                air.Sample(Array.Empty<Vector4>(), width, true, 0f, 0f, 0f);
                Require(air.AirVolume > 0f, "床が溝の入口を塞いでも空気を検出しません。");
                air.Sample(Array.Empty<Vector4>(), width, true, height, 0f, 0f);
                Require(air.AirVolume == 0f, "ヘッドを上げて下面を開けても空気が残ります。");
            }
        }

        private static Vector4 World(Vector3 local, float height, float tilt, float offset)
            => new(local.x + offset, height + Mathf.Tan(tilt) * local.x + local.y, local.z, 1f);

        private static float ComparePress(WaxFluidSimulation fluid, bool closed)
        {
            fluid.SetWaxKind(WaxKind.Runny);
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.ResetTrappedAirTrial(closed);
            Vector4[] initial = Positions(fluid);
            CheckTotals(fluid);
            float height = WaxFluidDemo.AirTrialStartHeight;
            MeasureAndCheckPositions(fluid, height, "押印前");
            Require(closed ? fluid.TrappedAir.AirVolume > 0f : fluid.TrappedAir.AirVolume == 0f,
                "制御配置の入口封止・開放端・閉塞端を検出できません。");
            while (height > WaxFluidDemo.AirTrialEndHeight)
            {
                height = Mathf.MoveTowards(height, WaxFluidDemo.AirTrialEndHeight,
                    WaxFluidDemo.AirTrialPressSpeed * WaxFluidSimulation.StepSeconds);
                fluid.Step(true, height, 0f);
            }
            MeasureAndCheckPositions(fluid, height, "押し切り");
            float fill = fluid.TrappedAir.FillFraction;
            if (closed)
            {
                int missing = 0;
                for (int i = 0; i < fluid.TrappedAir.SampleCount; i++)
                    if (fluid.TrappedAir.IsTrapped(i)) missing++;
                Require(missing > 0 && fluid.TrappedAir.AirLocalCenter.y > WaxFluidSimulation.GrooveDepth * 0.5f,
                    "閉塞した溝の天井側に欠けの区画がありません。");
            }
            CheckTotals(fluid);
            fluid.Reset();
            SameAll(initial, Positions(fluid), "同量比較のリセットで初期配置が変わりました。");
            Require(!fluid.TrappedAir.HasSample && fluid.TrappedAir.AirVolume == 0f,
                "リセットしても閉じ込め空気が残っています。");
            CheckTotals(fluid);
            return fill;
        }

        private static void MeasureAndCheckPositions(WaxFluidSimulation fluid, float height, string phase)
        {
            // The old check compared two ComparePress endpoints. FillGrid's atomic insertion can
            // reorder PBF float sums, and CommitParticles writes those step results to _Positions.
            // Bracket MeasureTrappedAir itself with readbacks of the same simulation, with no Step between them.
            Vector4[] before = Positions(fluid);
            fluid.MeasureTrappedAir(true, height, 0f);
            Vector4[] after = Positions(fluid);
            string mode = fluid.ClosedGrooveEnds ? "閉塞" : "開放";
            Require(before.Length == after.Length, $"06-1 {mode}・{phase}：計測前後で粒子数が変わりました。");
            float maxDelta = 0f;
            for (int i = 0; i < before.Length; i++)
                maxDelta = Mathf.Max(maxDelta, Vector3.Distance(before[i], after[i]));
            bool sameBits = MemoryMarshal.AsBytes(before.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(after.AsSpan()));
            string result = $"06-1 {mode}・{phase}：計測前後の最大位置差 {maxDelta:G9} mm／全成分のビット一致 {sameBits}。"
                + "合格条件は最大位置差 0 mm かつ全成分のビット一致。";
            Require(sameBits && maxDelta == 0f, result);
            Debug.Log(result);
        }

        private static void CheckTotals(WaxFluidSimulation fluid)
        {
            long red = fluid.ReadColorTotals();
            Require(fluid.Count == WaxBeadMelting.MaximumParticles && fluid.Count * WaxBeadMelting.GramsPerParticle == 1.5m,
                "空気の試験で投入量1.5gが変わりました。");
            Require(red == WaxParticleColor.BatchRedUnits && fluid.ColorErrorUnits == 0
                && WaxParticleColor.Grams(red) == 0.6m
                && WaxParticleColor.Grams((long)fluid.Count * WaxParticleColor.Units - red) == 0.9m,
                "空気の試験で赤0.6gまたは金0.9gの総量が変わりました。");
            var colors = new int[fluid.Count];
            fluid.RedUnits.GetData(colors, 0, 0, colors.Length);
            foreach (int color in colors)
                Require(color >= 0 && color <= WaxParticleColor.Units, "空気の試験で色成分が範囲外です。");
            foreach (Vector4 point in Positions(fluid))
                Require(!float.IsNaN(point.sqrMagnitude) && !float.IsInfinity(point.sqrMagnitude)
                    && point.y >= WaxFluidSimulation.ParticleRadius - 0.001f, // 仮: 既存チェックと同じ許容差 (mm)。
                    "空気の試験で非数または床抜けがあります。");
        }
    }
}
#endif
