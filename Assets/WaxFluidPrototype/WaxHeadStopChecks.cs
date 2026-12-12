#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // Exercise the actual input transition, fixed-step controller and recording gates.
    public sealed partial class WaxFluidDemo
    {
        [MenuItem("シーリングワックス/検証/23 固化蝋でのヘッド停止")]
        public static void CheckSolidStampStop()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var simulation = new WaxFluidSimulation();
            simulation.Initialize(shader);
            // Inactive so Start/Update cannot create a second solver or advance between assertions.
            var host = new GameObject("23 固化蝋でのヘッド停止") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            try
            {
                var demo = host.AddComponent<WaxFluidDemo>();
                demo.fluid = simulation;
                demo.demoCamera = host.AddComponent<Camera>();
                using var density = new WaxDensityFieldRenderer(demo.demoCamera, simulation);
                demo.densityRenderer = density;
                for (int speed = 0; speed < PressSpeeds.Length; speed++)
                {
                    demo.pressSpeedIndex = speed;
                    demo.CheckSolidDisk(0);
                    demo.CheckSolidDisk(1);
                    demo.CheckFreezingStep();
                }
                demo.CheckFixedPoolChanges();
                demo.CheckPartialStampStop();
                demo.CheckBlockedSecondPress();
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
            Debug.Log($"23 合格：押し面から{WaxFluidSimulation.SolidStampZoneDepth:F1}mm上のゾーンで停止。"
                + "単色6層・隙間1.8/2.3mm・全3速度、降下中の固化、部分固化、傾き・ずれ・溝、再上昇と二度押しを確認。");
        }

        private const float StampTolerance = 0.00001f; // mm, single-precision arithmetic
        private const float SolidDiskSurface = 2f * WaxFluidSimulation.ParticleRadius + 5f * WaxFluidSimulation.Spacing;

        private void CheckSolidDisk(int gap)
        {
            gapIndex = gap;
            fluid.ResetSolidificationTrial();
            Require(fluid.SolidCount == fluid.Count && fluid.ReheatSide == 0, "05-2 単色固化蝋の初期状態が不正です。");
            Vector4[] initial = Positions(fluid);
            Require(stampHeight == RaisedStampHeight && stampTiltDegrees == 0f && stampOffset == 0f,
                "水平な待機位置から開始していません。");
            TogglePress();
            CheckDescentToZone(SolidDiskSurface);
            SameAll(initial, Positions(fluid), "押下中に単色固化蝋が移動しました。");
            Debug.Log($"23 隙間 {LoweredStampHeights[gap]:F1}mm・{PressSpeeds[pressSpeedIndex]}mm/s、停止 {stampHeight:F6}mm。");
            CheckRaiseAfterStop();
            SameAll(initial, Positions(fluid), "再上昇で単色固化蝋が移動しました。");
        }

        private void CheckDescentToZone(float surface)
        {
            float stopHeight = surface - WaxFluidSimulation.SolidStampZoneDepth;
            float travel = PressSpeeds[pressSpeedIndex] * WaxFluidSimulation.StepSeconds;
            float expected = stampHeight;
            int steps = Mathf.CeilToInt((expected - stopHeight) / travel) + 3;
            for (int i = 0; i < steps; i++)
            {
                expected = Mathf.MoveTowards(expected, stopHeight, travel);
                Advance();
                Require(Mathf.Abs(stampHeight - expected) <= StampTolerance && stampHeight >= stopHeight - StampTolerance,
                    $"停止ゾーンを越えたか、停止が早すぎます。ステップ {i}、高さ {stampHeight:F6} / {expected:F6} mm。");
                Require(fullPressAt < 0f && captureAtFullPress, "固化蝋で押し切りを記録しました。");
            }
            Require(blockedBySolid, "固化蝋による停止を表示していません。");
            Require(surface < stampHeight + StampThickness, "固化蝋がヘッド上面に達しました。");
        }

        private void CheckRaiseAfterStop()
        {
            TogglePress();
            Require(!pressed && !blockedBySolid && releasing && !paused, "停止後に上昇を開始できません。");
            int limit = Mathf.CeilToInt(RaisedStampHeight / (PressSpeeds[releaseSpeedIndex] * WaxFluidSimulation.StepSeconds)) + 1;
            for (int i = 0; i < limit && releasing; i++) Advance();
            Require(!releasing && stampHeight == RaisedStampHeight, "待機位置に戻りません。");
            Require(fullPressAt < 0f && !cutImprintHeight.HasValue && !cutImprintOffset.HasValue && imprintMeasurement == null,
                "停止した押印に押し切りまたは刻印の記録が残りました。");
        }

        private void CheckFreezingStep()
        {
            // Two separated drops. At the default contact cooling rate the first is still
            // liquid after step one and freezes during step two, just as the face crosses it.
            fluid.ResetMelting();
            var drop = new Vector4(-4f, 4f, 0f, 1f);
            Require(fluid.TryAppendParticles(new[] { drop }, 1, null, fluid.SolidificationTemperature + 0.28f)
                && fluid.TryAppendParticles(new[] { new Vector4(6f, 1f, 0f, 1f) }, 1)
                && fluid.CapturePouredWax(), "降下中の固化試験を準備できません。");
            fluid.Reset();
            float travel = PressSpeeds[pressSpeedIndex] * WaxFluidSimulation.StepSeconds;
            stampHeight = drop.y + WaxFluidSimulation.ParticleRadius + 1.5f * travel;
            TogglePress();
            Advance();
            fluid.ReadThermalSummary();
            Vector4 before = Positions(fluid)[0];
            float surface = before.y + WaxFluidSimulation.ParticleRadius;
            float nextHeight = stampHeight - travel;
            Require(fluid.SolidCount == 0 && !blockedBySolid && stampHeight > surface && nextHeight < surface,
                "固化直前の降下ステップが想定と異なります。");
            Advance();
            fluid.ReadThermalSummary();
            Require(fluid.SolidCount == 1, "降下中の2ステップ目に粒子が固化しませんでした。");
            Require(!blockedBySolid && Mathf.Abs(stampHeight - nextHeight) <= StampTolerance,
                "固化蝋が停止ゾーンに届く前にヘッドの降下が制限されました。");
            Same(before, Positions(fluid)[0], "固化した瞬間に粒子が移動しました。");
            CheckDescentToZone(surface);
            Same(before, Positions(fluid)[0], "停止ゾーンに達するまでに固化粒子が移動しました。");
            CheckRaiseAfterStop();
        }

        private void CheckFixedPoolChanges()
        {
            // A cold pool can be reused only while both its footprint and phase remain fixed.
            fluid.ResetSolidificationTrial();
            const float stopHeight = SolidDiskSurface - WaxFluidSimulation.SolidStampZoneDepth;
            stampHeight = stopHeight;
            TogglePress();
            Advance();
            Require(blockedBySolid, "固化蝋で停止しません。");
            AdjustStampTilt(5f);
            Advance();
            Require(blockedBySolid && stampHeight > stopHeight, "傾き変更前の停止位置が残りました。");
            AdjustStampTilt(-5f);
            CheckRaiseAfterStop();
            stampHeight = stopHeight;
            TogglePress();
            Advance();
            fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.InitialWaxTemperature);
            Advance();
            Require(!blockedBySolid && stampHeight < stopHeight, "再融解後も古い固化面で停止しました。");
            CheckRaiseAfterStop();
        }

        private void CheckPartialStampStop()
        {
            const float radius = WaxFluidSimulation.ParticleRadius;
            var solid = new[]
            {
                new Vector4(0f, 6f, 0f, 1f),       // Under the groove at zero offset.
                new Vector4(3.5f, 8f, 12.7f, 1f),  // In the collision annulus only after the offset.
                new Vector4(0f, 15f, 13f, 1f)      // Always outside the judgment circle.
            };
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(solid, solid.Length, null, WaxThermalModel.AmbientTemperature)
                && fluid.TryAppendParticles(new[] { new Vector4(-6f, 2f, 0f, 1f) }, 1)
                && fluid.CapturePouredWax(), "部分固化試験を準備できません。");
            fluid.Reset();
            float grooveStop = solid[0].y + radius
                - Mathf.Min(WaxFluidSimulation.GrooveDepth + WaxFluidSimulation.SolidStampZoneDepth, StampThickness);
            stampHeight = grooveStop + 0.1f;
            TogglePress();
            Advance();
            Require(blockedBySolid && Mathf.Abs(stampHeight - grooveStop) <= StampTolerance, "溝の深さまたは判定円が不正です。");
            Require(solid[0].y + radius <= stampHeight + StampThickness, "溝直下の固化蝋がヘッド上面を超えました。");
            AdjustStampOffset(3f);
            AdjustStampTilt(10f);
            Advance();
            float rise = 0.5f * Mathf.Tan(10f * Mathf.Deg2Rad);
            float edgeStop = solid[1].y + radius - WaxFluidSimulation.SolidStampZoneDepth;
            Require(Mathf.Abs(stampHeight - (edgeStop - rise)) <= StampTolerance, "傾き・横移動後の判定端が不正です。");
            TogglePause();
            AdjustStampTilt(-20f);
            RefreshStampPose();
            Require(Mathf.Abs(stampHeight - (edgeStop + rise)) <= StampTolerance, "一時停止中の傾き変更で停止ゾーンを越えました。");
            TogglePause();
            var current = Positions(fluid);
            for (int i = 0; i < solid.Length; i++) Same(solid[i], current[i], "部分固化した蝋が移動しました。");
            CheckRaiseAfterStop();

            // Leave only an outside solid. A liquid press must reach the configured gap on time.
            AdjustStampTilt(10f);
            AdjustStampOffset(-3f);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(new[] { solid[2] }, 1, null, WaxThermalModel.AmbientTemperature)
                && fluid.TryAppendParticles(new[] { new Vector4(-4f, 2f, 0f, 1f) }, 1)
                && fluid.CapturePouredWax(), "判定円外の試験を準備できません。");
            fluid.Reset();
            TogglePress();
            float expected = RaisedStampHeight;
            while (expected > WaxFluidSimulation.RimPressGap)
            {
                expected = Mathf.MoveTowards(expected, WaxFluidSimulation.RimPressGap,
                    PressSpeeds[pressSpeedIndex] * WaxFluidSimulation.StepSeconds);
                Advance();
                Require(stampHeight == expected && !blockedBySolid && (fullPressAt >= 0f) == (expected == WaxFluidSimulation.RimPressGap),
                    "円外の固化粒子が通常の降下または押し切り時刻を変えました。");
            }
            Require(!captureAtFullPress && fullPressAt == simulatedTime, "液体の押し切り計測がありません。");
            TogglePress();
            Require(cutImprintHeight == WaxFluidSimulation.RimPressGap, "液体の押し切り高さを記録していません。");
            for (int i = 0; releasing && i < 200; i++) Advance();
            Require(!releasing && stampHeight == RaisedStampHeight, "通常の押印後に待機位置に戻りません。");
        }

        private void CheckBlockedSecondPress()
        {
            fluid.ResetMelting();
            var part = new Vector4(4f, WaxFluidSimulation.RimPressGap - WaxFluidSimulation.ParticleRadius, 0f, 1f);
            Require(fluid.TryAppendParticles(new[] { part }, 1, null, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), "二度押し用の固化蝋を準備できません。");
            fluid.Reset();
            var cut = fluid.CutPattern(WaxCutPattern.Circle, 0f, fluid.GrooveWidth, System.Array.Empty<Vector3>());
            secondPressHeight = WaxFluidSimulation.RimPressGap + WaxFluidSimulation.BackingGap;
            Require(fluid.TryMountPart(cut, RaisedStampHeight, secondPressHeight) && fluid.TryPourBackground(0f),
                "二度押し試験を準備できません。");
            fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.AmbientTemperature);
            cutImprintHeight = cutImprintOffset = null;
            TogglePress();
            for (int i = 0; i < 100 && !blockedBySolid; i++) Advance();
            float stopHeight = 2f * WaxFluidSimulation.ParticleRadius + 2f * WaxFluidSimulation.PreviousSpacing
                + 4f * WaxFluidSimulation.Spacing - WaxFluidSimulation.SolidStampZoneDepth;
            Require(blockedBySolid && Mathf.Abs(stampHeight - stopHeight) <= StampTolerance,
                "装着パーツを除いた背景の固化蝋で停止しません。");
            CheckRaiseAfterStop();
            Require(fluid.MountedPartCount == 1, "未完了の二度押しで装着パーツが外れました。");
        }
    }
}
#endif
