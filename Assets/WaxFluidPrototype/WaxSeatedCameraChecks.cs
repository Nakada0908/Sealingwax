#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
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
            if (reportProgress?.Invoke("座り視点の半球180°回転範囲（ヨー±90°・ピッチ±80°・基準角復帰）", 0f) == true)
                yield break;

            // a. 定数検証（単一定数で一元管理・感度は不変更）
            float panHalf = WaxFirstPersonInteractions.SeatedYawPanHalfRangeDegrees;
            float minPitch = WaxFirstPersonInteractions.SeatedMinPitchDegrees;
            float maxPitch = WaxFirstPersonInteractions.SeatedMaxPitchDegrees;
            float sens = WaxFirstPersonInteractions.MouseSensitivityDegreesPerPixel;

            Require(Mathf.Abs(panHalf - 90f) <= Tolerance,
                $"313 座り視点のヨー半角が 90° ではありません: {panHalf:F3}°");
            Require(Mathf.Abs(minPitch - (-80f)) <= Tolerance
                && minPitch == WaxFirstPersonInteractions.MinPitchDegrees,
                $"313 座り視点の最小ピッチが全体制限 -80° と不一致です: {minPitch:F3}° vs {WaxFirstPersonInteractions.MinPitchDegrees:F3}°");
            Require(Mathf.Abs(maxPitch - 80f) <= Tolerance
                && maxPitch == WaxFirstPersonInteractions.MaxPitchDegrees,
                $"313 座り視点の最大ピッチが全体制限 +80° と不一致です: {maxPitch:F3}° vs {WaxFirstPersonInteractions.MaxPitchDegrees:F3}°");
            Require(Mathf.Abs(sens - 0.18f) <= 1e-6f,
                $"313 マウス感度が既定値 0.18 から変更されています: {sens:F6}");

            var (baseYaw, basePitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles();

            // b. ヨー ±90° の端点到達と範囲外クランプ（180°超の折り返しを避けて ±95°/±150° を使用）
            var (clampLeftEdgeYaw, clampLeftEdgePitch) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw - 90f, basePitch);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, clampLeftEdgeYaw) - (-90f)) <= Tolerance
                && Mathf.Abs(clampLeftEdgePitch - basePitch) <= Tolerance,
                $"313 ClampSeatedAngles の左端点 -90° が不正です: delta={Mathf.DeltaAngle(baseYaw, clampLeftEdgeYaw):F3}°, pitch={clampLeftEdgePitch:F3}°");

            var (clampRightEdgeYaw, clampRightEdgePitch) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw + 90f, basePitch);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, clampRightEdgeYaw) - 90f) <= Tolerance
                && Mathf.Abs(clampRightEdgePitch - basePitch) <= Tolerance,
                $"313 ClampSeatedAngles の右端点 +90° が不正です: delta={Mathf.DeltaAngle(baseYaw, clampRightEdgeYaw):F3}°, pitch={clampRightEdgePitch:F3}°");

            var (stepLeftEdgeYaw, stepLeftEdgePitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, -90f / sens, 0f);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, stepLeftEdgeYaw) - (-90f)) <= Tolerance
                && Mathf.Abs(stepLeftEdgePitch - basePitch) <= Tolerance,
                $"313 StepSeatedLook の左端点 -90° が不正です: delta={Mathf.DeltaAngle(baseYaw, stepLeftEdgeYaw):F3}°, pitch={stepLeftEdgePitch:F3}°");

            var (stepRightEdgeYaw, stepRightEdgePitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 90f / sens, 0f);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, stepRightEdgeYaw) - 90f) <= Tolerance
                && Mathf.Abs(stepRightEdgePitch - basePitch) <= Tolerance,
                $"313 StepSeatedLook の右端点 +90° が不正です: delta={Mathf.DeltaAngle(baseYaw, stepRightEdgeYaw):F3}°, pitch={stepRightEdgePitch:F3}°");

            float[] overYawOffsets = { 95f, 150f };
            for (int i = 0; i < overYawOffsets.Length; i++)
            {
                float offset = overYawOffsets[i];
                var (overLeftYaw, _) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw - offset, basePitch);
                Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, overLeftYaw) - (-90f)) <= Tolerance,
                    $"313 ClampSeatedAngles(-{offset:F0}°) が -90° にクランプされませんでした: {Mathf.DeltaAngle(baseYaw, overLeftYaw):F3}°");
                var (overRightYaw, _) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw + offset, basePitch);
                Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, overRightYaw) - 90f) <= Tolerance,
                    $"313 ClampSeatedAngles(+{offset:F0}°) が +90° にクランプされませんでした: {Mathf.DeltaAngle(baseYaw, overRightYaw):F3}°");
            }

            var (stepOverLeftYaw, _) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, -150f / sens, 0f);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, stepOverLeftYaw) - (-90f)) <= Tolerance,
                $"313 StepSeatedLook(-150°) が -90° にクランプされませんでした: {Mathf.DeltaAngle(baseYaw, stepOverLeftYaw):F3}°");
            var (stepOverRightYaw, _) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 150f / sens, 0f);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, stepOverRightYaw) - 90f) <= Tolerance,
                $"313 StepSeatedLook(+150°) が +90° にクランプされませんでした: {Mathf.DeltaAngle(baseYaw, stepOverRightYaw):F3}°");

            var (pushLeftYaw, _) = WaxFirstPersonInteractions.StepSeatedLook(stepLeftEdgeYaw, basePitch, -50f, 0f);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, pushLeftYaw) - (-90f)) <= Tolerance,
                $"313 左端点からの追加入力が -90° に留まりませんでした: {Mathf.DeltaAngle(baseYaw, pushLeftYaw):F3}°");
            var (pushRightYaw, _) = WaxFirstPersonInteractions.StepSeatedLook(stepRightEdgeYaw, basePitch, 50f, 0f);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, pushRightYaw) - 90f) <= Tolerance,
                $"313 右端点からの追加入力が +90° に留まりませんでした: {Mathf.DeltaAngle(baseYaw, pushRightYaw):F3}°");

            // c. ピッチ -80° / +80° 到達と範囲外クランプ
            var (_, clampMinPitch) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw, -80f);
            Require(Mathf.Abs(clampMinPitch - (-80f)) <= Tolerance,
                $"313 ClampSeatedAngles の最小ピッチ -80° が不正です: {clampMinPitch:F3}°");
            var (_, clampMaxPitch) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw, 80f);
            Require(Mathf.Abs(clampMaxPitch - 80f) <= Tolerance,
                $"313 ClampSeatedAngles の最大ピッチ +80° が不正です: {clampMaxPitch:F3}°");

            var (stepMinPitchYaw, stepMinPitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 0f, (basePitch - (-80f)) / sens);
            Require(Mathf.Abs(stepMinPitch - (-80f)) <= Tolerance
                && Mathf.Abs(Mathf.DeltaAngle(baseYaw, stepMinPitchYaw)) <= Tolerance,
                $"313 StepSeatedLook の最小ピッチ -80° が不正です: yawDelta={Mathf.DeltaAngle(baseYaw, stepMinPitchYaw):F3}°, pitch={stepMinPitch:F3}°");
            var (stepMaxPitchYaw, stepMaxPitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 0f, (basePitch - 80f) / sens);
            Require(Mathf.Abs(stepMaxPitch - 80f) <= Tolerance
                && Mathf.Abs(Mathf.DeltaAngle(baseYaw, stepMaxPitchYaw)) <= Tolerance,
                $"313 StepSeatedLook の最大ピッチ +80° が不正です: yawDelta={Mathf.DeltaAngle(baseYaw, stepMaxPitchYaw):F3}°, pitch={stepMaxPitch:F3}°");

            float[] overPitches = { 85f, 150f };
            for (int i = 0; i < overPitches.Length; i++)
            {
                float p = overPitches[i];
                var (_, clampedNegPitch) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw, -p);
                Require(Mathf.Abs(clampedNegPitch - (-80f)) <= Tolerance,
                    $"313 ClampSeatedAngles(-{p:F0}°) が -80° にクランプされませんでした: {clampedNegPitch:F3}°");
                var (_, clampedPosPitch) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw, p);
                Require(Mathf.Abs(clampedPosPitch - 80f) <= Tolerance,
                    $"313 ClampSeatedAngles(+{p:F0}°) が +80° にクランプされませんでした: {clampedPosPitch:F3}°");
            }

            var (_, stepOverMinPitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 0f, 2000f);
            Require(Mathf.Abs(stepOverMinPitch - (-80f)) <= Tolerance,
                $"313 StepSeatedLook(deltaY=+2000) が -80° にクランプされませんでした: {stepOverMinPitch:F3}°");
            var (_, stepOverMaxPitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 0f, -2000f);
            Require(Mathf.Abs(stepOverMaxPitch - 80f) <= Tolerance,
                $"313 StepSeatedLook(deltaY=-2000) が +80° にクランプされませんでした: {stepOverMaxPitch:F3}°");

            // d. 基準角への復帰（デルタ 0 で基準どおり＋端点からの往復復帰）
            var (zeroYaw, zeroPitch) = WaxFirstPersonInteractions.StepSeatedLook(baseYaw, basePitch, 0f, 0f);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, zeroYaw)) <= Tolerance
                && Mathf.Abs(zeroPitch - basePitch) <= Tolerance,
                $"313 StepSeatedLook(0, 0) が基準角を保持しませんでした: yawDelta={Mathf.DeltaAngle(baseYaw, zeroYaw):F3}°, pitch={zeroPitch:F3}° vs {basePitch:F3}°");

            var (clampBaseYaw, clampBasePitch) = WaxFirstPersonInteractions.ClampSeatedAngles(baseYaw, basePitch);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, clampBaseYaw)) <= Tolerance
                && Mathf.Abs(clampBasePitch - basePitch) <= Tolerance,
                $"313 ClampSeatedAngles(base) が基準角を保持しませんでした: yawDelta={Mathf.DeltaAngle(baseYaw, clampBaseYaw):F3}°, pitch={clampBasePitch:F3}° vs {basePitch:F3}°");

            var (returnFromLeftUpYaw, returnFromLeftUpPitch) = WaxFirstPersonInteractions.StepSeatedLook(
                stepLeftEdgeYaw, stepMinPitch, 90f / sens, (-80f - basePitch) / sens);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, returnFromLeftUpYaw)) <= Tolerance
                && Mathf.Abs(returnFromLeftUpPitch - basePitch) <= Tolerance,
                $"313 左上端(-90°, -80°)からの基準角復帰が不正です: yawDelta={Mathf.DeltaAngle(baseYaw, returnFromLeftUpYaw):F3}°, pitch={returnFromLeftUpPitch:F3}° vs {basePitch:F3}°");

            var (returnFromRightDownYaw, returnFromRightDownPitch) = WaxFirstPersonInteractions.StepSeatedLook(
                stepRightEdgeYaw, stepMaxPitch, -90f / sens, (80f - basePitch) / sens);
            Require(Mathf.Abs(Mathf.DeltaAngle(baseYaw, returnFromRightDownYaw)) <= Tolerance
                && Mathf.Abs(returnFromRightDownPitch - basePitch) <= Tolerance,
                $"313 右下端(+90°, +80°)からの基準角復帰が不正です: yawDelta={Mathf.DeltaAngle(baseYaw, returnFromRightDownYaw):F3}°, pitch={returnFromRightDownPitch:F3}° vs {basePitch:F3}°");

            onJudgmentLine?.Invoke(
                $"PASS 313 座り視点の半球180°回転範囲: ヨー±{panHalf:F1}°（端点到達・範囲外クランプ）・ピッチ[{minPitch:F1}°, {maxPitch:F1}°]（全体制限到達・範囲外クランプ）・基準角復帰(baseYaw={baseYaw:F1}°, basePitch={basePitch:F1}°・delta0維持・端点往復)");
        }
    }
}
#endif
