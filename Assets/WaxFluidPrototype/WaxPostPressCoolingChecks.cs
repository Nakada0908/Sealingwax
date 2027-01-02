#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目395：実プレイで押す工程完了後（冷やす工程の間）の冷却速度にだけ専用加速倍率（初期値 2.0 仮）を掛け、
    // 外す条件（CanReleaseHead）の式が不変かつ試作モードでは倍率が掛からないことを検証する。
    public sealed partial class WaxFluidDemo
    {
        private const float PostPressCoolingTolerance = 1e-3f;
        private const float PostPressCoolingScaleTolerance = 1e-4f;

        internal static IEnumerable<object> RunPostPressCoolingChecks(
            Action<string> onJudgmentLine, Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("設定集約・不変定数・適用ポリシーの検証", 0f) == true)
                yield break;

            CheckPostPressCoolingConfigAndConstants(onJudgmentLine);
            CheckPostPressCoolingPolicy(onJudgmentLine);
            yield return null;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "395 Compute Shader と GPU インスタンシングが必要です。");

            if (reportProgress?.Invoke("単体GPU冷却倍率・非対象除外・外す条件不変の検証", 0.25f) == true)
                yield break;

            CheckPostPressCoolingGpuUnit(onJudgmentLine);
            yield return null;

            if (reportProgress?.Invoke("Atelier 実プレイと試作モードの統合検証", 0.6f) == true)
                yield break;

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);

            try
            {
                var save = new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName));
                Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
                WaxFluidDemo demo = null;
                try
                {
                    Require(atelierScene.IsValid() && atelierScene.isLoaded,
                        $"395 Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                    demo = FindDemoInScene(atelierScene);
                    Require(demo != null, "395 Atelier シーンに WaxFluidDemo が見つかりません。");

                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save, initializeNewGame: true);

                    VerifyAtelierRealPlayPostPressCooling(demo, onJudgmentLine);
                    yield return null;

                    if (reportProgress?.Invoke("試作モード（PressTrial）非適用の検証", 0.85f) == true)
                        yield break;

                    VerifyPressTrialNoPostPressCooling(demo, onJudgmentLine);
                }
                finally
                {
                    if (demo != null)
                    {
                        demo.SetFirstPersonCursorLock(false);
                        demo.ReleaseResources();
                    }
                    if (atelierScene.IsValid())
                        EditorSceneManager.ClosePreviewScene(atelierScene);
                }

                yield return null;
                VerifyTrialSceneNoPostPressCooling(onJudgmentLine);
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static ComputeShader LoadPostPressCoolingSolver()
        {
            Require(SystemInfo.supportsComputeShaders, "395 検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "395 流体ソルバー（WaxFluid.compute）が見つかりません。");
            return shader;
        }

        private static float ReadSingleTemperature(WaxFluidSimulation fluid)
        {
            var data = new Vector4[1];
            fluid.ThermalState.GetData(data, 0, 0, 1);
            return data[0].x;
        }

        private static void CheckPostPressCoolingConfigAndConstants(Action<string> onJudgmentLine)
        {
            Require(Mathf.Abs(WaxBalanceConfig.DefaultPostPressCoolingSpeedMultiplier - 2f) <= PostPressCoolingScaleTolerance,
                $"395 DefaultPostPressCoolingSpeedMultiplier が 2.0 ではありません: {WaxBalanceConfig.DefaultPostPressCoolingSpeedMultiplier}");

            WaxBalanceConfig defaults = ScriptableObject.CreateInstance<WaxBalanceConfig>();
            try
            {
                Require(Mathf.Abs(defaults.PostPressCoolingSpeedMultiplier - 2f) <= PostPressCoolingScaleTolerance,
                    $"395 新規 WaxBalanceConfig の初期値が 2.0 ではありません: {defaults.PostPressCoolingSpeedMultiplier}");

                defaults.PostPressCoolingSpeedMultiplier = 0f;
                Require(Mathf.Abs(defaults.ResolvePostPressCoolingSpeedMultiplier() - 2f) <= PostPressCoolingScaleTolerance,
                    "395 0f 設定時のフォールバックが既定値 2.0 になりません。");
                defaults.PostPressCoolingSpeedMultiplier = -1f;
                Require(Mathf.Abs(defaults.ResolvePostPressCoolingSpeedMultiplier() - 2f) <= PostPressCoolingScaleTolerance,
                    "395 負値設定時のフォールバックが既定値 2.0 になりません。");
                defaults.PostPressCoolingSpeedMultiplier = float.NaN;
                Require(Mathf.Abs(defaults.ResolvePostPressCoolingSpeedMultiplier() - 2f) <= PostPressCoolingScaleTolerance,
                    "395 NaN 設定時のフォールバックが既定値 2.0 になりません。");
                defaults.PostPressCoolingSpeedMultiplier = 0.5f;
                Require(Mathf.Abs(defaults.ResolvePostPressCoolingSpeedMultiplier() - 1f) <= PostPressCoolingScaleTolerance,
                    "395 1 未満の正値設定が 1.0 以上へクランプされません。");
                defaults.PostPressCoolingSpeedMultiplier = 1f;
                Require(Mathf.Abs(defaults.ResolvePostPressCoolingSpeedMultiplier() - 1f) <= PostPressCoolingScaleTolerance,
                    "395 1.0 設定が維持されません。");
                defaults.PostPressCoolingSpeedMultiplier = 2.5f;
                Require(Mathf.Abs(defaults.ResolvePostPressCoolingSpeedMultiplier() - 2.5f) <= PostPressCoolingScaleTolerance,
                    "395 2.5 設定が維持されません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(defaults);
            }

            WaxBalanceConfig asset = WaxBalance.Current;
            Require(asset != null
                && Mathf.Abs(asset.PostPressCoolingSpeedMultiplier - 2f) <= PostPressCoolingScaleTolerance
                && Mathf.Abs(asset.ResolvePostPressCoolingSpeedMultiplier() - 2f) <= PostPressCoolingScaleTolerance,
                $"395 WaxBalance.Current の初期倍率が 2.0 ではありません: {asset?.PostPressCoolingSpeedMultiplier}");

            // 熱モデル定数と CanReleaseHead しきい値定数が不変であること。
            Require(WaxThermalModel.AmbientTemperature == 25f
                && WaxThermalModel.CoolingTailTemperature == 55f
                && WaxThermalModel.CoolingTailSpeed == 1.0f
                && WaxThermalModel.DefaultAirCooling == 0.0525f
                && WaxThermalModel.DefaultBulkCooling == 0.0245f
                && WaxThermalModel.DefaultMarbleExchange == 0.15f
                && WaxThermalModel.DefaultBaseCooling == 0.00875f
                && WaxThermalModel.DefaultSiliconeMatExchange == 0.09f
                && WaxThermalModel.DefaultHeadExchange == 0.80f
                && WaxThermalModel.FreshAirCooling == 0.055f
                && WaxThermalModel.LegacyAirExchange == 0.035f
                && WaxThermalModel.SpoonCoolingExchange == 0.06f
                && WaxFluidSimulation.PressWindowCoolingScale == 0.25f
                && WaxFluidSimulation.DefaultHeadReleaseSolidFraction == 0.98f
                && WaxFluidSimulation.HeadReleaseTemperatureCeiling == 40f,
                "395 熱モデル定数または外す条件しきい値定数が変更されています。");

            onJudgmentLine?.Invoke("PASS 395 設定集約(WaxBalanceConfig初期値2.0・不正値保護)・熱モデル定数および外す条件定数の不変");
        }

        private static void CheckPostPressCoolingPolicy(Action<string> onJudgmentLine)
        {
            string[] scenes = { "Atelier", WaxPlayCanvasUi.TrialSceneName };
            bool[] bools = { false, true };
            foreach (string sceneName in scenes)
            {
                bool isTrial = WaxPlayCanvasUi.IsTrialSceneName(sceneName);
                foreach (WaxPlayMode mode in Enum.GetValues(typeof(WaxPlayMode)))
                foreach (bool melting in bools)
                foreach (bool isPressed in bools)
                foreach (bool isReleasing in bools)
                foreach (bool pressCompleted in bools)
                foreach (bool blocked in bools)
                foreach (bool canRelease in bools)
                foreach (bool doublePress in bools)
                {
                    bool expected = !isTrial
                        && mode == WaxPlayMode.FirstPersonPlay
                        && !melting
                        && isPressed
                        && !isReleasing
                        && pressCompleted
                        && !blocked
                        && !canRelease
                        && !doublePress;
                    bool actual = ShouldAcceleratePostPressCooling(
                        mode, sceneName, melting, isPressed, isReleasing, pressCompleted, blocked, canRelease, doublePress);
                    Require(actual == expected,
                        $"395 ShouldAcceleratePostPressCooling({mode}, {sceneName}, melting={melting}, pressed={isPressed}, "
                        + $"releasing={isReleasing}, done={pressCompleted}, blocked={blocked}, release={canRelease}, double={doublePress}) = {actual} (期待: {expected})");
                }
            }

            onJudgmentLine?.Invoke("PASS 395 適用ポリシー全組み合わせ（Atelier実プレイ×押印完了後Cool工程のみ真）");
        }

        private static void CheckPostPressCoolingGpuUnit(Action<string> onJudgmentLine)
        {
            const float dt = WaxFluidSimulation.StepSeconds;
            const float radius = WaxFluidSimulation.ParticleRadius;
            const float room = WaxThermalModel.AmbientTemperature;
            const float multiplier = WaxBalanceConfig.DefaultPostPressCoolingSpeedMultiplier;

            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(LoadPostPressCoolingSolver());
            fluid.SetHeatTransfer(false, 0f);

            // 1) 押印後 80℃（55℃超・溝外 x=6f のヘッド接触層）: 1x と 2x で指数冷却ステップが厳密一致し ΔT 比が ≈ 2.0。
            float MeasurePostPressStep(float startTemp, float height, float exposure, float scale,
                out float measuredScale, out float measuredTail)
            {
                fluid.Reset(usePresetAmount: true, presetParticleLimit: 1);
                fluid.Positions.SetData(new[] { new Vector4(6f, radius, 0f, 1f) });
                fluid.Step(true, height, 0f); // 押印開始（pressCoolingHoldStartedPress = true）
                fluid.ThermalState.SetData(new[] { new Vector4(startTemp, 1f, startTemp <= fluid.SolidificationTemperature ? 1f : 0f, exposure) });
                fluid.Step(true, height, 0f, postPressCoolingScale: scale); // 同高維持で pressCoolingHoldCompleted = true
                measuredScale = fluid.LastStepCoolingScale;
                measuredTail = fluid.LastStepCoolingTailSpeed;
                return ReadSingleTemperature(fluid);
            }

            fluid.SetCoolingRates(
                WaxThermalModel.DefaultAirCooling, WaxThermalModel.DefaultBulkCooling,
                0f, 0f, WaxThermalModel.DefaultHeadExchange);
            float t80One = MeasurePostPressStep(80f, 2f * radius, 1f, 1f, out float s80One, out float tail80One);
            float t80Two = MeasurePostPressStep(80f, 2f * radius, 1f, multiplier, out float s80Two, out float tail80Two);
            float rate80 = WaxThermalModel.DefaultAirCooling + WaxThermalModel.DefaultHeadExchange;
            float expected80One = room + (80f - room) * Mathf.Exp(-rate80 * dt);
            float expected80Two = room + (80f - room) * Mathf.Exp(-rate80 * multiplier * dt);
            float ratio80 = (80f - t80Two) / (80f - t80One);
            Require(s80One == 1f && tail80One == WaxThermalModel.CoolingTailSpeed
                && s80Two == multiplier && tail80Two == WaxThermalModel.CoolingTailSpeed * multiplier
                && Mathf.Abs(t80One - expected80One) < PostPressCoolingTolerance
                && Mathf.Abs(t80Two - expected80Two) < PostPressCoolingTolerance
                && Mathf.Abs(ratio80 - multiplier) < 0.01f,
                $"395 押印後80℃比較が不正です: t1={t80One:F5}(期待{expected80One:F5}), t2={t80Two:F5}(期待{expected80Two:F5}), "
                + $"ratio={ratio80:F4}, scale={s80One}/{s80Two}, tail={tail80One}/{tail80Two}");

            // 2) 押印後 50℃（55℃以下・ヘッド非接触の内部放熱）: 線形冷却下限も 2.0× に加速。
            fluid.SetCoolingRates(
                WaxThermalModel.DefaultAirCooling, WaxThermalModel.DefaultBulkCooling,
                0f, 0f, 0f);
            float t50One = MeasurePostPressStep(50f, RaisedStampHeight, 0f, 1f, out float s50One, out float tail50One);
            float t50Two = MeasurePostPressStep(50f, RaisedStampHeight, 0f, multiplier, out float s50Two, out float tail50Two);
            float expected50One = 50f - WaxThermalModel.CoolingTailSpeed * dt;
            float expected50Two = 50f - WaxThermalModel.CoolingTailSpeed * multiplier * dt;
            Require(s50One == 1f && tail50One == WaxThermalModel.CoolingTailSpeed
                && s50Two == multiplier && tail50Two == WaxThermalModel.CoolingTailSpeed * multiplier
                && Mathf.Abs(t50One - expected50One) < PostPressCoolingTolerance
                && Mathf.Abs(t50Two - expected50Two) < PostPressCoolingTolerance,
                $"395 押印後50℃下限冷却比較が不正です: t1={t50One:F5}(期待{expected50One:F5}), t2={t50Two:F5}(期待{expected50Two:F5}), "
                + $"scale={s50One}/{s50Two}, tail={tail50One}/{tail50Two}");

            // 3) 非対象の除外確認（postPressCoolingScale=2.0 を渡しても倍率 1.0 または 0.25 のまま）。
            fluid.SetCoolingRates(
                WaxThermalModel.DefaultAirCooling, WaxThermalModel.DefaultBulkCooling,
                WaxThermalModel.DefaultMarbleExchange, WaxThermalModel.DefaultSiliconeMatExchange,
                WaxThermalModel.DefaultHeadExchange);

            // 3a) スプーン内（contained）
            float MeasureSpoon(float scale)
            {
                fluid.ResetMelting();
                fluid.SetSpoonTemperature(room);
                var p = new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + radius, 0f, 0f);
                Require(fluid.TryAppendParticles(new[] { p }, 1, temperature: 80f), "395 スプーン粒子を追加できません。");
                fluid.Step(true, RaisedStampHeight, 0f, postPressCoolingScale: scale);
                Require(fluid.LastStepCoolingScale == 1f && fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                    $"395 スプーン内で冷却倍率が掛かっています: scale={fluid.LastStepCoolingScale}, tail={fluid.LastStepCoolingTailSpeed}");
                return ReadSingleTemperature(fluid);
            }
            float spoonOne = MeasureSpoon(1f);
            float spoonTwo = MeasureSpoon(multiplier);
            Require(Mathf.Abs(spoonOne - spoonTwo) < PostPressCoolingTolerance,
                $"395 スプーン内冷却が倍率で変化しました: t1={spoonOne:F5}, t2={spoonTwo:F5}");

            // 3b) 冷却ホールド中（押下前・降下中）
            fluid.Reset(usePresetAmount: true, presetParticleLimit: 1);
            fluid.Positions.SetData(new[] { new Vector4(6f, radius, 0f, 1f) });
            fluid.Step(false, RaisedStampHeight, 0f, postPressCoolingScale: multiplier);
            Require(fluid.LastStepCoolingScale == WaxFluidSimulation.PressWindowCoolingScale
                && fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                $"395 押下前の冷却ホールドが維持されません: scale={fluid.LastStepCoolingScale}, tail={fluid.LastStepCoolingTailSpeed}");
            fluid.Step(true, RaisedStampHeight - 1f, 0f, postPressCoolingScale: multiplier);
            Require(fluid.LastStepCoolingScale == WaxFluidSimulation.PressWindowCoolingScale
                && fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                $"395 押下開始ステップで冷却ホールドが維持されません: scale={fluid.LastStepCoolingScale}, tail={fluid.LastStepCoolingTailSpeed}");
            fluid.Step(true, RaisedStampHeight - 2f, 0f, postPressCoolingScale: multiplier);
            Require(fluid.LastStepCoolingScale == WaxFluidSimulation.PressWindowCoolingScale
                && fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                $"395 降下中の冷却ホールドが維持されません: scale={fluid.LastStepCoolingScale}, tail={fluid.LastStepCoolingTailSpeed}");

            // 3c) 離型中（releasing: true）
            fluid.Step(true, RaisedStampHeight - 2f, 0f, releasing: true, postPressCoolingScale: multiplier);
            Require(fluid.LastStepCoolingScale == 1f && fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                $"395 離型中に冷却倍率が掛かっています: scale={fluid.LastStepCoolingScale}, tail={fluid.LastStepCoolingTailSpeed}");

            // 3d) 片面再加熱・エンボス加熱
            fluid.Reset(usePresetAmount: true, presetParticleLimit: 1);
            fluid.Positions.SetData(new[] { new Vector4(6f, radius, 0f, 1f) });
            fluid.Step(true, 2f * radius, 0f);
            fluid.SetReheating(1);
            fluid.Step(true, 2f * radius, 0f, postPressCoolingScale: multiplier);
            Require(fluid.LastStepCoolingScale == 1f && fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                $"395 片面再加熱中に冷却倍率が掛かっています: scale={fluid.LastStepCoolingScale}, tail={fluid.LastStepCoolingTailSpeed}");
            fluid.SetReheating(0);
            fluid.SetEmbossHeating(true);
            fluid.Step(true, 2f * radius, 0f, postPressCoolingScale: multiplier);
            Require(fluid.LastStepCoolingScale == 1f && fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                $"395 エンボス加熱中に冷却倍率が掛かっています: scale={fluid.LastStepCoolingScale}, tail={fluid.LastStepCoolingTailSpeed}");
            fluid.SetEmbossHeating(false);

            // 4) CanReleaseHead の条件式不変（接触層全固化 + プール平均 <= 40℃、98%未満でも境界不変）。
            fluid.Reset(usePresetAmount: true, presetParticleLimit: 20);
            fluid.Step(true, 2f * radius, 0f); // headContactPose を確立
            var releasePositions = new Vector4[20];
            var releaseThermal = new Vector4[20];
            releasePositions[0] = new Vector4(32f, 0f, 0f, WaxFluidSimulation.OutsideTrayParticle);
            releaseThermal[0] = new Vector4(80f, -1f, 0f, 0f);
            for (int i = 1; i < 20; i++)
            {
                releasePositions[i] = new Vector4(6f, radius, 0f, 1f);
                releaseThermal[i] = new Vector4(41f, 1f, 1f, 0f);
            }
            fluid.Positions.SetData(releasePositions);
            fluid.ThermalState.SetData(releaseThermal);
            fluid.ReadThermalSummary(true);
            Require(fluid.SolidFraction < WaxFluidSimulation.DefaultHeadReleaseSolidFraction
                && fluid.HeadContactSolidFraction == 1f
                && !fluid.CanReleaseHead,
                "395 CanReleaseHead がプール平均 41℃ で真になりました。");

            for (int i = 1; i < 20; i++) releaseThermal[i] = new Vector4(40f, 1f, 1f, 0f);
            fluid.ThermalState.SetData(releaseThermal);
            fluid.ReadThermalSummary(true);
            Require(fluid.PouredTemperature == WaxFluidSimulation.HeadReleaseTemperatureCeiling
                && fluid.Temperature > WaxFluidSimulation.HeadReleaseTemperatureCeiling
                && fluid.CanReleaseHead,
                "395 CanReleaseHead がプール平均 40℃（接触層全固化）で真になりません。");

            // 5) 到達ステップ数の高速化（80℃ → Tenacious固化点60℃、ヘッド接触＋大理石）。
            int StepsToSolidify(float scale)
            {
                fluid.Reset(usePresetAmount: true, presetParticleLimit: 1);
                fluid.Positions.SetData(new[] { new Vector4(6f, radius, 0f, 1f) });
                fluid.Step(true, 2f * radius, 0f);
                fluid.ThermalState.SetData(new[] { new Vector4(80f, 1f, 0f, 1f) });
                for (int step = 1; step <= 2400; step++)
                {
                    fluid.Step(true, 2f * radius, 0f, postPressCoolingScale: scale);
                    if (ReadSingleTemperature(fluid) <= fluid.SolidificationTemperature)
                        return step;
                }
                throw new InvalidOperationException($"395 scale={scale} で 2400 ステップ以内に固化温度へ到達しませんでした。");
            }
            int steps1x = StepsToSolidify(1f);
            int steps2x = StepsToSolidify(multiplier);
            float speedup = steps1x / (float)steps2x;
            Require(steps2x < steps1x && speedup >= 1.8f && speedup <= 2.2f,
                $"395 固化到達の加速比が想定外です: 1x={steps1x}step, 2x={steps2x}step, 比={speedup:F3}");

            onJudgmentLine?.Invoke(
                $"PASS 395 GPU単体: 80℃ΔT比={ratio80:F3}・50℃下限2倍・スプーン/ホールド/離型/加熱除外・"
                + $"CanReleaseHead(41℃偽/40℃真)・固化到達 {steps1x}→{steps2x}step (×{speedup:F2})");
        }

        private static void AdvanceUntilFullPress(WaxFluidDemo demo, float expectedHoldScale, string context)
        {
            const int maxPressSteps = 600;
            for (int i = 0; i < maxPressSteps && demo.fullPressAt < 0f; i++)
            {
                demo.Advance();
                Require(!demo.blockedBySolid, $"395 {context} の降下中に固化蝋で停止しました。");
                Require(Mathf.Abs(demo.fluid.LastStepCoolingScale - expectedHoldScale) <= PostPressCoolingScaleTolerance
                    && Mathf.Abs(demo.fluid.LastStepCoolingTailSpeed - WaxThermalModel.CoolingTailSpeed) <= PostPressCoolingScaleTolerance,
                    $"395 {context} の降下中に冷却倍率が変化しました (step={i}): "
                    + $"scale={demo.fluid.LastStepCoolingScale}, tail={demo.fluid.LastStepCoolingTailSpeed}");
            }
            Require(demo.fullPressAt >= 0f, $"395 {context} で押し切りに到達しませんでした。");
        }

        private static void VerifyAtelierRealPlayPostPressCooling(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            Require(demo.IsAtelierRealPlayUiTarget && demo.meltingMode,
                "395 Atelier 実プレイの初期状態が不正です。");

            // 溶かす工程（スプーン内）は倍率 1.0。
            demo.Advance();
            Require(demo.fluid.LastStepCoolingScale == 1f
                && demo.fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed
                && !demo.IsPostPressCoolingAccelerated,
                $"395 実プレイ溶かす工程で冷却倍率が掛かっています: scale={demo.fluid.LastStepCoolingScale}, tail={demo.fluid.LastStepCoolingTailSpeed}");

            // 実プレイ押印遷移（注ぎ完了後〜押し切り前は冷却ホールド 0.25x、押し切り後の Cool 工程だけ 2.0x）。
            demo.meltingMode = false;
            demo.ResetTrial(usePresetAmount: true);
            for (int i = 0; i < 60; i++) demo.Advance();
            Require(Mathf.Abs(demo.fluid.LastStepCoolingScale - WaxFluidSimulation.PressWindowCoolingScale) <= PostPressCoolingScaleTolerance
                && Mathf.Abs(demo.fluid.LastStepCoolingTailSpeed - WaxThermalModel.CoolingTailSpeed) <= PostPressCoolingScaleTolerance
                && !demo.IsPostPressCoolingAccelerated,
                $"395 実プレイ押下前の冷却ホールドが不正です: scale={demo.fluid.LastStepCoolingScale}, tail={demo.fluid.LastStepCoolingTailSpeed}");

            demo.fluid.SetAllParticleTemperaturesForDebug(85f);
            demo.TogglePress();
            AdvanceUntilFullPress(demo, WaxFluidSimulation.PressWindowCoolingScale, "実プレイ");

            demo.fluid.ReadThermalSummary(true);
            demo.UpdateWorkFlow();
            Require(demo.workFlow.CurrentStep == WaxWorkStep.Cool
                && !demo.fluid.CanReleaseHead
                && demo.IsPostPressCoolingAccelerated,
                $"395 押し切り直後に Cool 工程／加速対象になりません: step={demo.workFlow.CurrentStep}, "
                + $"canRelease={demo.fluid.CanReleaseHead}, accelerated={demo.IsPostPressCoolingAccelerated}");

            demo.Advance();
            Require(Mathf.Abs(demo.fluid.LastStepCoolingScale - 2f) <= PostPressCoolingScaleTolerance
                && Mathf.Abs(demo.fluid.LastStepCoolingTailSpeed - 2f * WaxThermalModel.CoolingTailSpeed) <= PostPressCoolingScaleTolerance,
                $"395 実プレイ Cool 工程で既定倍率 2.0 が適用されません: scale={demo.fluid.LastStepCoolingScale}, tail={demo.fluid.LastStepCoolingTailSpeed}");

            WaxBalanceConfig overrideConfig = ScriptableObject.CreateInstance<WaxBalanceConfig>();
            try
            {
                overrideConfig.PostPressCoolingSpeedMultiplier = 2.5f;
                using (WaxBalance.OverrideForChecks(overrideConfig))
                {
                    demo.Advance();
                    Require(Mathf.Abs(demo.fluid.LastStepCoolingScale - 2.5f) <= PostPressCoolingScaleTolerance
                        && Mathf.Abs(demo.fluid.LastStepCoolingTailSpeed - 2.5f * WaxThermalModel.CoolingTailSpeed) <= PostPressCoolingScaleTolerance,
                        $"395 WaxBalanceConfig の倍率上書き(2.5)が反映されません: scale={demo.fluid.LastStepCoolingScale}, tail={demo.fluid.LastStepCoolingTailSpeed}");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(overrideConfig);
            }

            // 離型開始後は倍率 1.0 に戻る。
            demo.TogglePress();
            Require(demo.releasing && !demo.IsPostPressCoolingAccelerated,
                "395 離型開始後に加速対象のままになっています。");
            demo.Advance();
            Require(demo.fluid.LastStepCoolingScale == 1f
                && demo.fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                $"395 離型中に冷却倍率が 1.0 に戻りません: scale={demo.fluid.LastStepCoolingScale}, tail={demo.fluid.LastStepCoolingTailSpeed}");

            onJudgmentLine?.Invoke("PASS 395 Atelier実プレイ: 溶かす1.0/降下0.25/Cool工程2.0(上書き2.5追従)/離型1.0");
        }

        private static void VerifyPressTrialNoPostPressCooling(WaxFluidDemo demo, Action<string> onJudgmentLine)
        {
            demo.SelectPlayMode(WaxPlayMode.PressTrial);
            Require(!demo.IsAtelierRealPlayUiTarget && !demo.meltingMode,
                "395 PressTrial への切替が不正です。");

            demo.ResetTrial(usePresetAmount: true);
            for (int i = 0; i < 60; i++) demo.Advance();
            demo.fluid.SetAllParticleTemperaturesForDebug(85f);
            demo.TogglePress();
            AdvanceUntilFullPress(demo, WaxFluidSimulation.PressWindowCoolingScale, "PressTrial");

            demo.fluid.ReadThermalSummary(true);
            Require(!demo.IsPostPressCoolingAccelerated,
                "395 試作モード PressTrial で IsPostPressCoolingAccelerated が真になっています。");

            for (int i = 0; i < 5; i++)
            {
                demo.Advance();
                Require(demo.fluid.LastStepCoolingScale == 1f
                    && demo.fluid.LastStepCoolingTailSpeed == WaxThermalModel.CoolingTailSpeed,
                    $"395 試作モード PressTrial 押印後に冷却倍率が掛かっています (step={i}): "
                    + $"scale={demo.fluid.LastStepCoolingScale}, tail={demo.fluid.LastStepCoolingTailSpeed}");
            }

            onJudgmentLine?.Invoke("PASS 395 試作モード（PressTrial）：押印後 5ステップ連続で倍率1.0・テール1.0℃/s維持");
        }

        private static void VerifyTrialSceneNoPostPressCooling(Action<string> onJudgmentLine)
        {
            Scene trialScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.TrialScenePath);
            try
            {
                Require(trialScene.IsValid() && trialScene.isLoaded,
                    $"395 試作シーンを開けませんでした: {WaxAtelierSceneChecks.TrialScenePath}");
                WaxFluidDemo trialDemo = FindDemoInScene(trialScene);
                Require(trialDemo != null, "395 試作シーンに WaxFluidDemo が見つかりません。");
                Require(trialDemo.IsTrialScene
                    && !ShouldAcceleratePostPressCooling(
                        WaxPlayMode.FirstPersonPlay, trialDemo.gameObject.scene.name,
                        false, true, false, true, false, false, false)
                    && !ShouldAcceleratePostPressCooling(
                        WaxPlayMode.PressTrial, trialDemo.gameObject.scene.name,
                        false, true, false, true, false, false, false),
                    $"395 試作シーン({WaxAtelierSceneChecks.TrialScenePath})で加速判定が真になっています。");
                onJudgmentLine?.Invoke($"PASS 395 試作シーン({WaxAtelierSceneChecks.TrialScenePath})は加速対象外");
            }
            finally
            {
                if (trialScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(trialScene);
            }
        }
    }
}
#endif
