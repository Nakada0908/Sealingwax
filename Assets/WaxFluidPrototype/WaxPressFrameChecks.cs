#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxPressFrameChecks
    {
        private const float Gap = 1.1f;
        private const float Tolerance = 0.001f;
        private const int DropSteps = 60;
        // 実プレイの最大8粒でも押し切り時の粒子中心は上縁を越えなかった。
        // 検証では二度押し用の予備容量も使い、11粒相当を一度に注ぐ。
        private const int OverflowBeads = 11;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "351 流体ソルバーが見つかりません。");
            var head = WaxStampHead.LoadSnowflake(out var generated);
            try
            {
                using var fluid = new WaxFluidSimulation(WaxParticleResolution.Standard);
                fluid.Initialize(shader);
                fluid.SetBaseKind(WaxBaseKind.SiliconeMat);
                fluid.SetStampMode(WaxStampMode.Product, head);
                CheckFrameControls(fluid);
                var cases = new[]
                {
                    (name: "不足", beads: 1, framed: true),
                    (name: "適量", beads: WaxBeadMelting.BeadsPerBatch, framed: true),
                    (name: "過剰", beads: OverflowBeads, framed: true),
                    (name: "無枠", beads: WaxBeadMelting.BeadsPerBatch, framed: false),
                };
                for (int i = 0; i < cases.Length; i++)
                {
                    var trial = cases[i];
                    string label = $"351 {trial.name} {trial.beads}粒相当";
                    if (reportProgress?.Invoke(label, (float)i / cases.Length) == true) yield break;
                    fluid.ResetMelting();
                    fluid.SetPressFrame(trial.framed);
                    int count = trial.beads * fluid.PortionsPerBead;
                    var drop = CreateDrop(count, fluid.ParticleSpacing);
                    Require(fluid.TryAppendParticles(drop, count, temperature: 95f), $"{label} 注入失敗");
                    for (int step = 0; step < DropSteps; step++)
                    {
                        fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
                        if (step % 8 == 7) yield return null;
                    }
                    Require(fluid.CapturePouredWax(), $"{label} 注いだ蝋を取得できません。");
                    fluid.Reset();
                    Require(fluid.Count == count, $"{label} 注入後の粒子数が一致しません。");
                    fluid.ReadPressStart(0f, 0f);
                    float height = WaxFluidSimulation.PressWindowGapThresholdMm;
                    for (int step = 0; height > Gap && step < WaxPatternFormingChecks.MaxPressSteps; step++)
                    {
                        float speed = WaxFluidDemo.PressApproachSpeed(height, Gap, WaxFluidDemo.DefaultPressSpeed);
                        height = fluid.Step(true, Mathf.MoveTowards(height, Gap, speed * WaxFluidSimulation.StepSeconds), 0f);
                        if (step % 8 == 7) yield return null;
                    }
                    Require(height == Gap, $"{label} 押し切りに到達しません。");
                    fluid.EvaluateProductForming(Gap);
                    CheckResult(fluid, label, trial.beads, trial.framed, onJudgmentLine);
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
            }
        }

        private static void CheckFrameControls(WaxFluidSimulation fluid)
        {
            Require(!fluid.PressFrame.HasValue, "351 初期状態でフレームが配置されています。");
            Require(WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.Pour, false)
                    .Contains(WaxOperationGuide.PlaceFrameButtonLabel)
                && WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.Release, true)
                    .Contains(WaxOperationGuide.RemoveFrameButtonLabel), "351 操作ガイドに枠の操作がありません。");
            fluid.SetPressFrame(true);
            Require(fluid.PressFrame?.CenterXZ == fluid.WorkMatCenterXZ, "351 枠とマットの中心が一致しません。");
            var stations = new WaxLayoutStationPlacement[WaxLayoutMarkers.Definitions.Length];
            for (int i = 0; i < stations.Length; i++)
                stations[i] = WaxLayoutSnapshot.Default.Get((WaxLayoutStation)i);
            var box = new WaxLayoutMarkerBox(new Vector3(4f, 0f, -3f), stations[(int)WaxLayoutStation.WorkMat].Box.Size);
            stations[(int)WaxLayoutStation.WorkMat] = new WaxLayoutStationPlacement(true, box, box.BottomCenter);
            fluid.ApplyLayout(new WaxLayoutSnapshot(stations));
            var center = new Vector2(4f, -3f);
            Require(fluid.PressFrame?.CenterXZ == center, "351 枠がマットの移動に追従しません。");
            fluid.ResetMelting();
            var points = new[]
            {
                new Vector4(center.x + FrameDescriptor.InnerRadiusMm, 1f, center.y, 1f),
                new Vector4(center.x - FrameDescriptor.OuterRadiusMm, 1f, center.y, 1f),
                new Vector4(center.x, FrameDescriptor.HeightMm + 1f, center.y + FrameDescriptor.InnerRadiusMm, 1f),
            };
            Require(fluid.TryAppendParticles(points, points.Length), "351 壁の接触試験を開始できません。");
            fluid.Step(false, WaxFluidDemo.RaisedStampHeight, 0f);
            var projected = Positions(fluid);
            Require(Mathf.Abs(projected[0].x - (points[0].x - fluid.CollisionRadius)) <= Tolerance
                && Mathf.Abs(projected[1].x - (points[1].x - fluid.CollisionRadius)) <= Tolerance
                && Mathf.Abs(projected[2].z - points[2].z) <= Tolerance, "351 内壁・外壁・上縁の投影が不正です。");
            fluid.SetPressFrame(false);
            Require(!fluid.PressFrame.HasValue, "351 フレームを外せません。");
            fluid.ApplyLayout(WaxLayoutSnapshot.Default);
        }

        // スプーンを離れた直後の液体を作業面の上から落とし、通常の注ぎ取り込みを通す。
        private static Vector4[] CreateDrop(int count, float spacing)
        {
            var points = new Vector4[count];
            float radius = Mathf.Min(7f * Mathf.Sqrt(count / (float)WaxBeadMelting.ParticlesPerBead),
                FrameDescriptor.InnerRadiusMm - 1.25f);
            int extent = Mathf.CeilToInt(radius / spacing);
            int index = 0;
            for (int layer = 0; index < count; layer++)
            for (int z = -extent; z <= extent && index < count; z++)
            for (int x = -extent; x <= extent && index < count; x++)
            {
                if ((x * x + z * z) * spacing * spacing > radius * radius) continue;
                points[index++] = new Vector4(x * spacing, 6f + layer * spacing, z * spacing, 1f);
            }
            return points;
        }

        private static void CheckResult(WaxFluidSimulation fluid, string label, int beads, bool framed,
            Action<string> onJudgmentLine)
        {
            float inner = FrameDescriptor.InnerRadiusMm - fluid.CollisionRadius;
            float outer = FrameDescriptor.OuterRadiusMm + fluid.CollisionRadius;
            float top = FrameDescriptor.HeightMm + fluid.CollisionRadius;
            float maxRadius = 0f;
            int contacts = 0, outside = 0, overflow = 0, penetrations = 0;
            foreach (var point in Positions(fluid))
            {
                float radius = Mathf.Sqrt(point.x * point.x + point.z * point.z);
                Require(float.IsFinite(radius) && float.IsFinite(point.y), $"{label} 粒子座標が不正です。");
                maxRadius = Mathf.Max(maxRadius, radius);
                if (point.y < top - Tolerance && Mathf.Abs(radius - inner) <= Tolerance) contacts++;
                if (radius > inner + Tolerance) outside++;
                if (radius > FrameDescriptor.InnerRadiusMm && point.y >= top - Tolerance) overflow++;
                if (radius > inner + Tolerance && radius < outer - Tolerance && point.y < top - Tolerance)
                    penetrations++;
            }
            string result = FormattableString.Invariant(
                $"{label} 最大半径={maxRadius:F3}mm 壁接触={contacts} 内壁外={outside} 越流={overflow} 壁侵入={penetrations}");
            Require(!framed || penetrations == 0, result);
            if (beads == 1)
                Require(maxRadius < inner - fluid.ParticleSpacing, result);
            else if (framed && beads == WaxBeadMelting.BeadsPerBatch)
                Require(contacts > 0 && outside == 0, result);
            else if (framed)
                Require(overflow > 0, result);
            else
                Require(maxRadius > FrameDescriptor.InnerRadiusMm, result);

            var stamp = fluid.FormedStamp;
            Require(stamp != null && stamp.Outline == fluid.ActiveStampOutline
                && stamp.FrameWall == (fluid.PressFrame?.Wall ?? Vector4.zero)
                && WaxStampHeightfield.IsCompatible(stamp.LocalFill), $"{label} 成形情報が不正です。");
            if (beads > 1) Require(fluid.PatternFormingOutcome == WaxPatternFormingOutcome.Formed, result);
            onJudgmentLine?.Invoke($"PASS {result}");
        }
    }
}
#endif
