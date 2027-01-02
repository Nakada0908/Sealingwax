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
    internal static class WaxSeatedCameraChecks
    {
        private const float Tolerance = 1e-3f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("座り視点カメラ（定義値・パン範囲とマット左右端・既定モード）", 0f) == true)
                yield break;

            CheckSeatedCameraDefaults(onJudgmentLine);
            CheckSeatedPanCoversMatEdges(onJudgmentLine);
            CheckSeatedIsDefaultPlayMode(onJudgmentLine);
        }

        private static void CheckSeatedCameraDefaults(Action<string> onJudgmentLine)
        {
            Require(WaxEnvironmentLayout.DeskWidthMm >= 1000f && WaxEnvironmentLayout.DeskWidthMm <= 1100f,
                $"302 机の幅が目安値 1000〜1100mm の範囲外です: {WaxEnvironmentLayout.DeskWidthMm}");
            Require(WaxEnvironmentLayout.DeskDepthMm >= 550f && WaxEnvironmentLayout.DeskDepthMm <= 600f,
                $"302 机の奥行が目安値 550〜600mm の範囲外です: {WaxEnvironmentLayout.DeskDepthMm}");

            float eyeAboveDesk = WaxEnvironmentLayout.SeatedEyeHeightAboveDeskMm;
            Require(eyeAboveDesk >= 400f && eyeAboveDesk <= 450f,
                $"302 座り視点の天板からの目線高さが 400〜450mm の範囲外です: {eyeAboveDesk}");

            float frontDistance = WaxEnvironmentLayout.SeatedDistanceFromDeskFrontMm;
            Require(frontDistance >= 50f && frontDistance <= 250f,
                $"302 座り視点の机手前縁からの距離が 50〜250mm の範囲外です: {frontDistance}");

            Vector3 eye = WaxEnvironmentLayout.SeatedEyeWorldPosition;
            Vector3 expectedEye = new(
                WaxEnvironmentLayout.DeskCenterXZ.x,
                WaxEnvironmentLayout.DeskTopY + eyeAboveDesk,
                WaxEnvironmentLayout.DeskFrontEdgeZ - frontDistance);
            Require(Vector3.Distance(eye, expectedEye) <= Tolerance,
                $"302 座り視点のワールド座標が定義値と不一致です: {eye} vs {expectedEye}");

            var (yaw, pitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles();
            Require(pitch > 0f && pitch < 75f,
                $"302 座り視点の初期ピッチが作業面を見下ろす角度ではありません: {pitch}");
            float centerDistance = Vector3.Distance(eye, WaxEnvironmentLayout.SeatedInitialLookTarget);
            Require(centerDistance <= WaxFirstPersonInteractions.InteractionReachMm,
                $"302 座り視点から作業面中心までの距離が操作リーチを超えています: {centerDistance:F1} > {WaxFirstPersonInteractions.InteractionReachMm:F1}");

            // シミュレーション依存座標が不変であること。
            Require(Mathf.Abs(WaxEnvironmentLayout.DeskTopY - (-2f)) <= Tolerance,
                $"302 DeskTopY が -2mm から変更されています: {WaxEnvironmentLayout.DeskTopY}");
            Require(WaxWorkbenchStage.FurnaceSidePosition == new Vector3(-46f, WaxWorkbenchStage.DeskTopY, 28f),
                $"302 炉座標が変更されています: {WaxWorkbenchStage.FurnaceSidePosition}");
            Require(WaxWorkbenchStage.MouldCenter == new Vector3(0f, 0f, -25.5f),
                $"302 型中心座標が変更されています: {WaxWorkbenchStage.MouldCenter}");
            Require(WaxWorkbenchStage.MouldSize == new Vector2(58f, 9f),
                $"302 型サイズが変更されています: {WaxWorkbenchStage.MouldSize}");
            Require(WaxWorkbenchStage.FurnaceSpoonOffset == new Vector3(-46f, 9f, 28f),
                $"302 炉上スプーンオフセットが変更されています: {WaxWorkbenchStage.FurnaceSpoonOffset}");

            // 全道具と最大マット四隅が机天板内に収まっていること。
            Rect desk = WaxEnvironmentLayout.DeskFootprintXZ;
            (string name, Vector3 pos)[] props =
            {
                ("作業マット", Vector3.zero),
                ("炉", WaxWorkbenchStage.FurnaceSidePosition),
                ("型", WaxWorkbenchStage.MouldCenter),
                ("ワックス皿", WaxWorkbenchStage.TrayPosition),
                ("リセット台", WaxWorkbenchStage.ResetStationPosition),
                ("ヘッド置き場", WaxWorkbenchStage.HeadStandPosition),
                ("完成品トレイ", WaxWorkbenchStage.FinishedTrayPosition),
            };
            for (int i = 0; i < props.Length; i++)
            {
                Vector2 xz = new(props[i].pos.x, props[i].pos.z);
                Require(xz.x >= desk.xMin && xz.x <= desk.xMax && xz.y >= desk.yMin && xz.y <= desk.yMax,
                    $"302 道具「{props[i].name}」が机天板の範囲外です: {xz} / {desk}");
            }

            foreach (var mat in WaxMatModelCatalog.All)
            {
                if (mat.WidthMm <= 0f || mat.DepthMm <= 0f) continue;
                float hx = mat.WidthMm * 0.5f;
                float hz = mat.DepthMm * 0.5f;
                Require(-hx >= desk.xMin && hx <= desk.xMax && -hz >= desk.yMin && hz <= desk.yMax,
                    $"302 マット「{mat.Id}」({mat.WidthMm}x{mat.DepthMm}mm) が机天板の範囲外です: {desk}");
            }

            onJudgmentLine?.Invoke(
                $"PASS 302 机寸法({WaxEnvironmentLayout.DeskWidthMm:F0}x{WaxEnvironmentLayout.DeskDepthMm:F0}x{WaxEnvironmentLayout.DeskHeightMm:F0}mm)・"
                + $"座り目線(天板+{eyeAboveDesk:F0}mm・縁から{frontDistance:F0}mm)・初期角(yaw={yaw:F1}°, pitch={pitch:F1}°)");
        }

        private static void CheckSeatedPanCoversMatEdges(Action<string> onJudgmentLine)
        {
            float panHalf = WaxFirstPersonInteractions.SeatedYawPanHalfRangeDegrees;
            float minPitch = WaxFirstPersonInteractions.SeatedMinPitchDegrees;
            float maxPitch = WaxFirstPersonInteractions.SeatedMaxPitchDegrees;
            Require(panHalf > 0f && panHalf <= 90f,
                $"302 座り視点の左右パン半角が妥当な範囲外です: {panHalf}");
            Require(minPitch == WaxFirstPersonInteractions.MinPitchDegrees
                && maxPitch == WaxFirstPersonInteractions.MaxPitchDegrees
                && minPitch < maxPitch,
                $"302 座り視点のピッチ範囲が全体制限と不一致です: [{minPitch}, {maxPitch}]");

            Vector3 eye = WaxEnvironmentLayout.SeatedEyeWorldPosition;
            var (baseYaw, basePitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles();

            var mats = new List<(string name, float widthMm, float depthMm)>
            {
                ("標準大理石", 62f, 62f),
                ("標準シリコンマット", 72f, 70f),
            };
            foreach (var model in WaxMatModelCatalog.All)
            {
                if (model.WidthMm > 0f && model.DepthMm > 0f)
                    mats.Add(($"マット({model.Id})", model.WidthMm, model.DepthMm));
            }

            float maxRequiredYaw = 0f;
            for (int i = 0; i < mats.Count; i++)
            {
                var (name, widthMm, depthMm) = mats[i];
                float hx = widthMm * 0.5f;
                float hz = depthMm * 0.5f;
                Vector3[] edgePoints =
                {
                    new(-hx, WaxEnvironmentLayout.WorkSurfaceY, 0f),
                    new(hx, WaxEnvironmentLayout.WorkSurfaceY, 0f),
                    new(-hx, WaxEnvironmentLayout.WorkSurfaceY, -hz),
                    new(hx, WaxEnvironmentLayout.WorkSurfaceY, -hz),
                    new(-hx, WaxEnvironmentLayout.WorkSurfaceY, hz),
                    new(hx, WaxEnvironmentLayout.WorkSurfaceY, hz),
                };
                for (int p = 0; p < edgePoints.Length; p++)
                {
                    var (targetYaw, targetPitch) = WaxFirstPersonInteractions.LookAtAngles(eye, edgePoints[p]);
                    float deltaYaw = Mathf.DeltaAngle(baseYaw, targetYaw);
                    maxRequiredYaw = Mathf.Max(maxRequiredYaw, Mathf.Abs(deltaYaw));
                    Require(Mathf.Abs(deltaYaw) <= panHalf,
                        $"302 {name} の端 {edgePoints[p]} がパン範囲 ±{panHalf:F1}° に収まりません (必要角 {deltaYaw:F2}°)");
                    Require(targetPitch >= minPitch && targetPitch <= maxPitch,
                        $"302 {name} の端 {edgePoints[p]} がチルト範囲 [{minPitch:F1}°, {maxPitch:F1}°] に収まりません (必要角 {targetPitch:F2}°)");
                }
            }

            // 左右ステーションもパン範囲・操作リーチ内であること。
            (string name, Vector3 pos)[] stations =
            {
                ("炉", WaxWorkbenchStage.FurnaceSidePosition),
                ("ワックス皿", WaxWorkbenchStage.TrayPosition),
                ("リセット台", WaxWorkbenchStage.ResetStationPosition),
                ("ヘッド置き場", WaxWorkbenchStage.HeadStandPosition),
                ("完成品トレイ", WaxWorkbenchStage.FinishedTrayPosition),
            };
            for (int i = 0; i < stations.Length; i++)
            {
                var (stationYaw, stationPitch) = WaxFirstPersonInteractions.LookAtAngles(eye, stations[i].pos);
                float deltaYaw = Mathf.DeltaAngle(baseYaw, stationYaw);
                float dist = Vector3.Distance(eye, stations[i].pos);
                Require(Mathf.Abs(deltaYaw) <= panHalf,
                    $"302 ステーション「{stations[i].name}」がパン範囲 ±{panHalf:F1}° 外です (deltaYaw={deltaYaw:F2}°)");
                Require(stationPitch >= minPitch && stationPitch <= maxPitch,
                    $"302 ステーション「{stations[i].name}」がチルト範囲 [{minPitch:F1}°, {maxPitch:F1}°] 外です (pitch={stationPitch:F2}°)");
                Require(dist <= WaxFirstPersonInteractions.InteractionReachMm,
                    $"302 ステーション「{stations[i].name}」が操作リーチ外です ({dist:F1}mm)");
            }

            // 極端なマウス入力（0°/360° 境界跨ぎを含む）でパン・チルトが正確にクランプされること。
            var (leftYaw, upPitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, -10000f, 10000f);
            float leftDelta = Mathf.DeltaAngle(baseYaw, leftYaw);
            Require(Mathf.Abs(leftDelta - (-panHalf)) <= Tolerance,
                $"302 左端パンのクランプが不正です: {leftDelta:F3}° vs {-panHalf:F3}°");
            Require(Mathf.Abs(upPitch - minPitch) <= Tolerance,
                $"302 上端チルトのクランプが不正です: {upPitch:F3}° vs {minPitch:F3}°");

            var (rightYaw, downPitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 10000f, -10000f);
            float rightDelta = Mathf.DeltaAngle(baseYaw, rightYaw);
            Require(Mathf.Abs(rightDelta - panHalf) <= Tolerance,
                $"302 右端パンのクランプが不正です: {rightDelta:F3}° vs {panHalf:F3}°");
            Require(Mathf.Abs(downPitch - maxPitch) <= Tolerance,
                $"302 下端チルトのクランプが不正です: {downPitch:F3}° vs {maxPitch:F3}°");

            var (clampedLeftYaw, _) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw - (panHalf + 40f), basePitch);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, clampedLeftYaw) - (-panHalf)) <= Tolerance,
                $"302 ClampSeatedAngles の左端クランプが不正です: {clampedLeftYaw:F3}°");
            var (clampedRightYaw, _) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw + (panHalf + 40f), basePitch);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, clampedRightYaw) - panHalf) <= Tolerance,
                $"302 ClampSeatedAngles の右端クランプが不正です: {clampedRightYaw:F3}°");

            onJudgmentLine?.Invoke(
                $"PASS 302 パン範囲 ±{panHalf:F1}°（マット端最大必要角 ±{maxRequiredYaw:F2}°）・チルト [{minPitch:F1}°, {maxPitch:F1}°]・全ステーション到達・クランプ整合");
        }

        private static void CheckSeatedIsDefaultPlayMode(Action<string> onJudgmentLine)
        {
            Require(WaxPlayModeState.DefaultFirstPersonCameraMode == WaxFirstPersonCameraMode.Seated,
                $"302 実プレイの既定カメラモードが Seated ではありません: {WaxPlayModeState.DefaultFirstPersonCameraMode}");
            Require(WaxPlayModeState.CameraModeLabel(WaxFirstPersonCameraMode.Seated) == "座り視点",
                $"302 Seated ラベルが不一致です: {WaxPlayModeState.CameraModeLabel(WaxFirstPersonCameraMode.Seated)}");
            Require(WaxPlayModeState.CameraModeLabel(WaxFirstPersonCameraMode.FreeWalk) == "歩行",
                $"302 FreeWalk ラベルが不一致です: {WaxPlayModeState.CameraModeLabel(WaxFirstPersonCameraMode.FreeWalk)}");

            var state = new WaxPlayModeState();
            Require(state.FirstPersonCameraMode == WaxFirstPersonCameraMode.Seated,
                $"302 初期 FirstPersonCameraMode が Seated ではありません: {state.FirstPersonCameraMode}");
            Require(!state.IsSeatedFirstPerson && !state.IsFreeWalkFirstPerson,
                "302 押印試験中に一人称カメラフラグが true になっています。");

            Require(state.TryTransitionTo(WaxPlayMode.FirstPersonPlay)
                && state.IsSeatedFirstPerson && !state.IsFreeWalkFirstPerson,
                "302 実プレイ遷移直後の既定カメラが座り視点になりませんでした。");

            // 歩行モードは別モードとして温存され、切替・復帰できること。
            Require(state.TrySetFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk)
                && state.IsFreeWalkFirstPerson && !state.IsSeatedFirstPerson,
                "302 実プレイ中に歩行モードへ切り替えできませんでした。");
            Require(!state.TrySetFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk),
                "302 同モード FreeWalk の再指定が false になりませんでした。");
            Require(state.TrySetFirstPersonCameraMode(WaxFirstPersonCameraMode.Seated)
                && state.IsSeatedFirstPerson && !state.IsFreeWalkFirstPerson,
                "302 歩行モードから座り視点へ戻れませんでした。");

            // 歩行状態で別プレイモードへ抜け、実プレイに入り直すと既定の座り視点へ戻ること。
            Require(state.TrySetFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk),
                "302 再テスト用の FreeWalk 切替に失敗しました。");
            Require(state.TryTransitionTo(WaxPlayMode.MeltingTrial)
                && !state.IsSeatedFirstPerson && !state.IsFreeWalkFirstPerson,
                "302 溶かす試験への遷移に失敗しました。");
            Require(state.TryTransitionTo(WaxPlayMode.FirstPersonPlay)
                && state.FirstPersonCameraMode == WaxFirstPersonCameraMode.Seated
                && state.IsSeatedFirstPerson,
                "302 実プレイ再突入時に既定の座り視点へ戻りませんでした。");

            bool unknownThrew = false;
            try
            {
                state.TrySetFirstPersonCameraMode((WaxFirstPersonCameraMode)999);
            }
            catch (ArgumentOutOfRangeException)
            {
                unknownThrew = true;
            }
            Require(unknownThrew, "302 未知の WaxFirstPersonCameraMode で例外が発生しませんでした。");

            onJudgmentLine?.Invoke("PASS 302 実プレイの既定カメラは座り視点（歩行モード温存・再突入既定復帰・未知値ガード）");
        }

        internal static IEnumerable<object> RunHemisphereLook(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("座り視点の見回し無効化・姿勢固定（入力不変・工程カメラ維持・歩行維持）", 0f) == true)
                yield break;

            // 項目370（ユーザー決定による前提変更）：
            // 旧313の半球180°プレイヤー見回し仕様から、プレイヤー操作による見回し入力を無効化し
            // 着座カメラ姿勢を基準角（および工程カメラの到着姿勢）に固定する仕様へ変更。
            Require(!WaxFirstPersonInteractions.SeatedPlayerLookEnabled,
                "313 座り視点のプレイヤー見回しフラグ（SeatedPlayerLookEnabled）が false ではありません。");
            float sens = WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel;
            Require(Mathf.Abs(sens - 0.18f) <= 1e-6f,
                $"313 マウス感度が既定値 0.18 から変更されています: {sens:F6}");

            const float strictTol = 1e-6f;
            Vector2[] testDeltas =
            {
                new(0f, 0f),
                new(-1f, 0f),
                new(1f, 0f),
                new(0f, -1f),
                new(0f, 1f),
                new(-500f, 300f),
                new(10000f, -10000f),
                new(-10000f, 10000f),
            };

            // 1. 既定基準角での単発・連続入力で一切変化しないこと。
            var (baseYaw, basePitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles();
            for (int i = 0; i < testDeltas.Length; i++)
            {
                Vector2 d = testDeltas[i];
                var (outYaw, outPitch) = WaxFirstPersonInteractions.ApplySeatedPlayerLookInput(baseYaw, basePitch, d.x, d.y);
                Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, outYaw)) <= strictTol
                    && Mathf.Abs(outPitch - basePitch) <= strictTol,
                    $"313 既定基準角で入力 {d} を与えた際に姿勢が変化しました: ({outYaw:F4}, {outPitch:F4}) vs ({baseYaw:F4}, {basePitch:F4})");
            }
            float seqYaw = baseYaw;
            float seqPitch = basePitch;
            for (int i = 0; i < 20; i++)
            {
                Vector2 d = testDeltas[i % testDeltas.Length];
                (seqYaw, seqPitch) = WaxFirstPersonInteractions.ApplySeatedPlayerLookInput(seqYaw, seqPitch, d.x, d.y, baseYaw);
            }
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, seqYaw)) <= strictTol
                && Mathf.Abs(seqPitch - basePitch) <= strictTol,
                $"313 連続20回入力で姿勢が変化しました: ({seqYaw:F4}, {seqPitch:F4}) vs ({baseYaw:F4}, {basePitch:F4})");

            // 2. 全工程カメラストップの基準角および 0°/360° 境界付近でも一切変化しないこと。
            foreach (WaxStepCameraStopId stopId in Enum.GetValues(typeof(WaxStepCameraStopId)))
            {
                WaxStepCameraStop stop = WaxStepCameras.ComputeStop(WaxLayoutSnapshot.Default, stopId);
                for (int i = 0; i < testDeltas.Length; i++)
                {
                    Vector2 d = testDeltas[i];
                    var (outYaw, outPitch) = WaxFirstPersonInteractions.ApplySeatedPlayerLookInput(
                        stop.BaseYawDegrees, stop.BasePitchDegrees, d.x, d.y, stop.BaseYawDegrees);
                    Require(Mathf.Abs(Mathf.DeltaAngle(stop.BaseYawDegrees, outYaw)) <= strictTol
                        && Mathf.Abs(outPitch - stop.BasePitchDegrees) <= strictTol,
                        $"313 ストップ {stopId} で入力 {d} を与えた際に姿勢が変化しました: ({outYaw:F4}, {outPitch:F4}) vs ({stop.BaseYawDegrees:F4}, {stop.BasePitchDegrees:F4})");
                }
            }

            float[] boundaryYaws = { 0f, 1f, 359f };
            for (int b = 0; b < boundaryYaws.Length; b++)
            {
                float yaw = boundaryYaws[b];
                var (outYaw, outPitch) = WaxFirstPersonInteractions.ApplySeatedPlayerLookInput(yaw, 15f, -10000f, 10000f, yaw);
                Require(Mathf.Abs(Mathf.DeltaAngle(yaw, outYaw)) <= strictTol
                    && Mathf.Abs(outPitch - 15f) <= strictTol,
                    $"313 境界角 yaw={yaw:F1}° で姿勢が変化しました: ({outYaw:F4}, {outPitch:F4})");
            }

            onJudgmentLine?.Invoke(
                $"PASS 313（前提変更370）座り視点プレイヤー見回し無効化: SeatedPlayerLookEnabled=false・全{Enum.GetValues(typeof(WaxStepCameraStopId)).Length}ストップ基準角および0°/360°境界で単発/連続入力不変");
            yield return null;

            if (reportProgress?.Invoke("実ランタイム着座カメラ姿勢固定・工程カメラ維持・歩行見回し維持", 0.5f) == true)
                yield break;

            // 3. 実ランタイム検証（WaxFluidDemo）
            WaxFluidDemo.VerifySeatedLookFixedInRuntime(onJudgmentLine);
        }
    }

    public sealed partial class WaxFluidDemo
    {
        internal static void VerifySeatedLookFixedInRuntime(Action<string> onJudgmentLine)
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "313 Compute Shader と GPU インスタンシングが必要です。");
            var computeShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var particle = AssetDatabase.LoadAssetAtPath<Shader>("Assets/WaxFluidPrototype/WaxParticles.shader");
            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(computeShader != null && particle != null && lit != null && particle.isSupported,
                "313 ランタイム検証に必要なシェーダーが見つからないか非対応です。");

            const float tol = 1e-3f;
            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            Scene previewScene = EditorSceneManager.NewPreviewScene();
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                Require(previewScene.IsValid() && previewScene.isLoaded,
                    "313 検証用の一時プレビューシーンを作成できませんでした。");
                var save = new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName));
                var host = new GameObject("313 seated look fixed runtime check") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(host, previewScene);
                host.SetActive(false);
                var demo = host.AddComponent<WaxFluidDemo>();
                try
                {
                    demo.fluidShader = computeShader;
                    demo.particleShader = particle;
                    demo.litShader = lit;
                    demo.particleResolution = WaxParticleResolution.Standard;
                    demo.InitializeRuntime(save);

                    Require(demo.playMode.IsSeatedFirstPerson,
                        $"313 起動直後が座り視点ではありません: {demo.playMode.Current}/{demo.playMode.FirstPersonCameraMode}");

                    Vector3 initialPos = demo.demoCamera.transform.position;
                    Quaternion initialRot = demo.demoCamera.transform.rotation;
                    float initialYaw = demo.firstPersonYaw;
                    float initialPitch = demo.firstPersonPitch;

                    Vector2[] lookInputs =
                    {
                        new(-300f, 0f),
                        new(300f, 0f),
                        new(0f, -200f),
                        new(0f, 200f),
                        new(10000f, -10000f),
                        new(-10000f, 10000f),
                    };
                    for (int i = 0; i < lookInputs.Length; i++)
                    {
                        demo.ApplyFirstPersonLookDelta(lookInputs[i]);
                        demo.PositionCamera();
                        Require(Mathf.Abs(Mathf.DeltaAngle(demo.firstPersonYaw, initialYaw)) <= tol
                            && Mathf.Abs(demo.firstPersonPitch - initialPitch) <= tol,
                            $"313 着座時に見回し入力 {lookInputs[i]} で視線角が変化しました: ({demo.firstPersonYaw:F3}, {demo.firstPersonPitch:F3}) vs ({initialYaw:F3}, {initialPitch:F3})");
                        Require(Vector3.Distance(demo.demoCamera.transform.position, initialPos) <= tol
                            && Quaternion.Angle(demo.demoCamera.transform.rotation, initialRot) <= tol,
                            $"313 着座時に見回し入力 {lookInputs[i]} でカメラ姿勢が変化しました。");
                    }

                    // 工程連動カメラ（項目337/340）の演出が残っていることを確認。
                    WaxStepCameraStop meltStop = demo.ComputeStepCameraStop(WaxStepCameraStopId.Melt);
                    demo.BeginSeatedStepCameraTransition(WaxStepCameraStopId.Melt);
                    Require(demo.stepCamera.IsTransitioning,
                        "313 工程カメラ遷移（Melt）が開始されませんでした。");
                    demo.AdvanceSeatedStepCamera(WaxStepCameras.DefaultTransitionSeconds * 0.5f);
                    demo.PositionCamera();
                    Vector3 meltWorldPos = demo.transform.TransformPoint(meltStop.Position);
                    float midDist = Vector3.Distance(demo.demoCamera.transform.position, meltWorldPos);
                    float startToMelt = Vector3.Distance(initialPos, meltWorldPos);
                    Require(startToMelt > tol && midDist > tol && midDist < startToMelt,
                        $"313 工程カメラ遷移中間位置が不正です: midDist={midDist:F2}, startToMelt={startToMelt:F2}");

                    demo.AdvanceSeatedStepCamera(WaxStepCameras.DefaultTransitionSeconds);
                    demo.PositionCamera();
                    Quaternion meltRot = meltStop.Pose.Rotation;
                    Require(!demo.stepCamera.IsTransitioning
                        && demo.stepCamera.CurrentStop == WaxStepCameraStopId.Melt
                        && Vector3.Distance(demo.demoCamera.transform.position, meltWorldPos) <= tol
                        && Quaternion.Angle(demo.demoCamera.transform.rotation, meltRot) <= tol,
                        "313 工程カメラが Melt ストップへ到達しませんでした。");

                    // 工程カメラ到着後もプレイヤー見回し入力では姿勢が変わらないこと。
                    for (int i = 0; i < lookInputs.Length; i++)
                    {
                        demo.ApplyFirstPersonLookDelta(lookInputs[i]);
                        demo.PositionCamera();
                        Require(Mathf.Abs(Mathf.DeltaAngle(demo.firstPersonYaw, meltStop.BaseYawDegrees)) <= tol
                            && Mathf.Abs(demo.firstPersonPitch - meltStop.BasePitchDegrees) <= tol
                            && Vector3.Distance(demo.demoCamera.transform.position, meltWorldPos) <= tol
                            && Quaternion.Angle(demo.demoCamera.transform.rotation, meltRot) <= tol,
                            $"313 Melt ストップ到着後に見回し入力 {lookInputs[i]} でカメラ姿勢が変化しました。");
                    }

                    // 歩行モードの見回しは維持されていること。
                    demo.SelectFirstPersonCameraMode(WaxFirstPersonCameraMode.FreeWalk);
                    Require(demo.playMode.IsFreeWalkFirstPerson,
                        "313 歩行モードへの切替に失敗しました。");
                    float walkYawBefore = demo.firstPersonYaw;
                    float walkPitchBefore = demo.firstPersonPitch;
                    demo.ApplyFirstPersonLookDelta(new Vector2(100f, -50f));
                    Require(Mathf.Abs(Mathf.DeltaAngle(walkYawBefore, demo.firstPersonYaw)) > 1f
                        && Mathf.Abs(demo.firstPersonPitch - walkPitchBefore) > 1f,
                        $"313 歩行モードの見回し操作まで無効化されています: yaw {walkYawBefore:F2}->{demo.firstPersonYaw:F2}, pitch {walkPitchBefore:F2}->{demo.firstPersonPitch:F2}");

                    onJudgmentLine?.Invoke(
                        "PASS 313 実ランタイム着座固定: 見回し入力で位置・回転・角度不変／工程カメラ(Melt)遷移維持・到着後も固定／歩行見回し維持");
                }
                finally
                {
                    demo.SetFirstPersonCursorLock(false);
                    demo.ReleaseResources();
                    UnityEngine.Object.DestroyImmediate(host);
                }
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (previewScene.IsValid())
                    EditorSceneManager.ClosePreviewScene(previewScene);
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }
    }
}
#endif
