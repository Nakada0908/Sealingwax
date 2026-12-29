#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxEnvironmentSetChecks
    {
        private const float Tolerance = 1e-3f;

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("環境セット（ゾーン非表示・机寸法と作業面・一人称床基準）", 0f) == true)
                yield break;

            CheckZoneVisibilityPolicy(onJudgmentLine);
            CheckDeskRoomAndPropLayout(onJudgmentLine);
            CheckFirstPersonFloorSpawnAndBounds(onJudgmentLine);
        }

        private static void CheckZoneVisibilityPolicy(Action<string> onJudgmentLine)
        {
            Require(WaxEnvironmentLayout.ShouldShowZones(WaxPlayMode.PressTrial),
                "300 押印試験でゾーン表示が無効になっています。");
            Require(WaxEnvironmentLayout.ShouldShowZones(WaxPlayMode.MeltingTrial),
                "300 溶かす試験でゾーン表示が無効になっています。");
            Require(!WaxEnvironmentLayout.ShouldShowZones(WaxPlayMode.FirstPersonPlay),
                "300 実プレイモードでゾーン表示が無効になっていません。");

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "300 検証用のシェーダーが見つかりません。");

            var parent = new GameObject("300 zone check");
            try
            {
                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                Require(stage.ZonesVisible, "300 初期状態でゾーン床パッドが表示されていません。");

                stage.SetZonesVisible(WaxEnvironmentLayout.ShouldShowZones(WaxPlayMode.FirstPersonPlay));
                Require(!stage.ZonesVisible, "300 実プレイモード適用後もゾーン床パッドが表示されています。");

                stage.SetZonesVisible(WaxEnvironmentLayout.ShouldShowZones(WaxPlayMode.PressTrial));
                Require(stage.ZonesVisible, "300 押印試験復帰後にゾーン床パッドが再表示されません。");

                stage.SetZonesVisible(WaxEnvironmentLayout.ShouldShowZones(WaxPlayMode.MeltingTrial));
                Require(stage.ZonesVisible, "300 溶かす試験復帰後にゾーン床パッドが再表示されません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }

            onJudgmentLine?.Invoke("PASS 300 実プレイモードでゾーン表示が無効になり試験モードでは表示を維持");
        }

        private static void CheckDeskRoomAndPropLayout(Action<string> onJudgmentLine)
        {
            Require(Mathf.Abs(WaxEnvironmentLayout.DeskWidthMm - 1500f) <= Tolerance,
                $"300 机の幅が定義値 1500mm と不一致です: {WaxEnvironmentLayout.DeskWidthMm}");
            Require(Mathf.Abs(WaxEnvironmentLayout.DeskDepthMm - 700f) <= Tolerance,
                $"300 机の奥行が定義値 700mm と不一致です: {WaxEnvironmentLayout.DeskDepthMm}");
            Require(Mathf.Abs(WaxEnvironmentLayout.DeskHeightMm - 750f) <= Tolerance,
                $"300 机の高さが定義値 750mm と不一致です: {WaxEnvironmentLayout.DeskHeightMm}");
            Require(Mathf.Abs(WaxEnvironmentLayout.DeskTopY - WaxWorkbenchStage.DeskTopY) <= Tolerance
                && Mathf.Abs(WaxEnvironmentLayout.DeskTopY - (-2f)) <= Tolerance,
                $"300 天板基準高さが DeskTopY (-2mm) と不一致です: {WaxEnvironmentLayout.DeskTopY}");
            Require(Mathf.Abs(WaxEnvironmentLayout.FloorY - (WaxEnvironmentLayout.DeskTopY - WaxEnvironmentLayout.DeskHeightMm)) <= Tolerance
                && Mathf.Abs(WaxEnvironmentLayout.FloorY - (-752f)) <= Tolerance,
                $"300 床高さが定義値と不一致です: {WaxEnvironmentLayout.FloorY}");

            // シミュレーション依存座標が変更されていないことを確認する。
            Require(WaxWorkbenchStage.FurnaceSidePosition == new Vector3(-46f, WaxWorkbenchStage.DeskTopY, 28f),
                $"300 炉座標が変更されています: {WaxWorkbenchStage.FurnaceSidePosition}");
            Require(WaxWorkbenchStage.MouldCenter == new Vector3(0f, 0f, -25.5f),
                $"300 型中心座標が変更されています: {WaxWorkbenchStage.MouldCenter}");
            Require(WaxWorkbenchStage.MouldSize == new Vector2(58f, 9f),
                $"300 型サイズが変更されています: {WaxWorkbenchStage.MouldSize}");
            Require(WaxWorkbenchStage.FurnaceSpoonOffset == new Vector3(-46f, 9f, 28f),
                $"300 炉上スプーンオフセットが変更されています: {WaxWorkbenchStage.FurnaceSpoonOffset}");

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(lit != null, "300 検証用のシェーダーが見つかりません。");

            var parent = new GameObject("300 desk check");
            try
            {
                using var stage = new WaxWorkbenchStage(parent.transform, lit);
                Vector3 deskScale = stage.DeskScaleMm;
                Require(Mathf.Abs(deskScale.x - WaxEnvironmentLayout.DeskWidthMm) <= Tolerance
                    && Mathf.Abs(deskScale.y - WaxEnvironmentLayout.DeskTopThicknessMm) <= Tolerance
                    && Mathf.Abs(deskScale.z - WaxEnvironmentLayout.DeskDepthMm) <= Tolerance,
                    $"300 机天板の寸法が定義値と不一致です: {deskScale}");

                Require(Mathf.Abs(stage.DeskTopWorldY - WaxEnvironmentLayout.DeskTopY) <= Tolerance,
                    $"300 机天板上面の高さが DeskTopY と不一致です: {stage.DeskTopWorldY}");
                Require(Mathf.Abs(stage.FloorWorldY - WaxEnvironmentLayout.FloorY) <= Tolerance,
                    $"300 部屋床の高さが FloorY と不一致です: {stage.FloorWorldY}");
                Require(Mathf.Abs(stage.DeskLegBottomWorldY - WaxEnvironmentLayout.FloorY) <= Tolerance,
                    $"300 机の脚底が床と一致しません: {stage.DeskLegBottomWorldY} vs {WaxEnvironmentLayout.FloorY}");
                float expectedLegTop = WaxEnvironmentLayout.DeskTopY - WaxEnvironmentLayout.DeskTopThicknessMm;
                Require(Mathf.Abs(stage.DeskLegTopWorldY - expectedLegTop) <= Tolerance,
                    $"300 机の脚上端が天板下面と一致しません: {stage.DeskLegTopWorldY} vs {expectedLegTop}");
                Require(stage.FurnaceLocalPosition == WaxWorkbenchStage.FurnaceSidePosition,
                    $"300 炉の配置座標が想定と不一致です: {stage.FurnaceLocalPosition}");

                stage.Update(WaxBaseKind.Marble, WaxFurnace.Candle, heating: false);
                Require(Mathf.Abs(stage.ActiveWorkSurfaceTopWorldY - WaxEnvironmentLayout.WorkSurfaceY) <= Tolerance
                    && Mathf.Abs(stage.DeskTopWorldY + WaxEnvironmentLayout.WorkSurfaceThicknessMm - stage.ActiveWorkSurfaceTopWorldY) <= Tolerance,
                    $"300 大理石作業面上面が定義値と一致しません: {stage.ActiveWorkSurfaceTopWorldY}");

                stage.Update(WaxBaseKind.SiliconeMat, WaxFurnace.Candle, heating: false);
                Require(Mathf.Abs(stage.ActiveWorkSurfaceTopWorldY - WaxEnvironmentLayout.WorkSurfaceY) <= Tolerance
                    && Mathf.Abs(stage.DeskTopWorldY + WaxEnvironmentLayout.WorkSurfaceThicknessMm - stage.ActiveWorkSurfaceTopWorldY) <= Tolerance,
                    $"300 シリコンマット作業面上面が定義値と一致しません: {stage.ActiveWorkSurfaceTopWorldY}");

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
                        $"300 道具「{props[i].name}」が机天板の範囲外です: {xz} / {desk}");
                }

                // 左＝溶かす場所・皿・リセット、中央＝作業マット・型、右＝ヘッド置き場・完成品トレイ
                Require(WaxWorkbenchStage.FurnaceSidePosition.x < 0f
                    && WaxWorkbenchStage.TrayPosition.x < 0f
                    && WaxWorkbenchStage.ResetStationPosition.x < 0f,
                    "300 左側の道具（炉・ワックス皿・リセット台）が X<0 に配置されていません。");
                Require(Mathf.Abs(WaxWorkbenchStage.MouldCenter.x) <= Tolerance,
                    "300 中央の型が X=0 に配置されていません。");
                Require(WaxWorkbenchStage.HeadStandPosition.x > 0f
                    && WaxWorkbenchStage.FinishedTrayPosition.x > 0f,
                    "300 右側の道具（ヘッド置き場・完成品トレイ）が X>0 に配置されていません。");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }

            onJudgmentLine?.Invoke("PASS 300 机の寸法(1500x700x750mm)・天板高さ(-2mm)・作業面(0mm)・床接地・左右中配置");
        }

        private static void CheckFirstPersonFloorSpawnAndBounds(Action<string> onJudgmentLine)
        {
            Require(Mathf.Abs(WaxEnvironmentLayout.EyeHeightFromFloorMm - 1600f) <= Tolerance,
                $"300 床からの目線高さが定義値 1600mm と不一致です: {WaxEnvironmentLayout.EyeHeightFromFloorMm}");
            Require(Mathf.Abs(WaxEnvironmentLayout.EyeHeightAboveDeskMm - 850f) <= Tolerance
                && Mathf.Abs(WaxFirstPersonInteractions.EyeHeightMm - 850f) <= Tolerance,
                $"300 天板からの目線高さが定義値 850mm と不一致です: {WaxFirstPersonInteractions.EyeHeightMm}");

            float spawnDist = WaxEnvironmentLayout.SpawnDistanceFromDeskFrontMm;
            Require(spawnDist >= 600f && spawnDist <= 800f,
                $"300 出現位置が机手前縁から 600〜800mm の範囲外です: {spawnDist}");
            Vector2 spawn = WaxEnvironmentLayout.FirstPersonSpawnXZ;
            Require(Mathf.Abs(spawn.x - WaxEnvironmentLayout.DeskCenterXZ.x) <= Tolerance
                && Mathf.Abs(spawn.y - (WaxEnvironmentLayout.DeskFrontEdgeZ - spawnDist)) <= Tolerance,
                $"300 出現位置が定義値と不一致です: {spawn}");

            Vector3 eye = WaxFirstPersonInteractions.EyeWorldPosition(spawn);
            float expectedEyeFromFloor = WaxEnvironmentLayout.FloorY + WaxEnvironmentLayout.EyeHeightFromFloorMm;
            float expectedEyeFromDesk = WaxEnvironmentLayout.DeskTopY + WaxFirstPersonInteractions.EyeHeightMm;
            Require(Mathf.Abs(eye.y - expectedEyeFromFloor) <= Tolerance
                && Mathf.Abs(eye.y - expectedEyeFromDesk) <= Tolerance,
                $"300 一人称の目線ワールドYが定義値と不一致です: {eye.y} (floor={expectedEyeFromFloor}, desk={expectedEyeFromDesk})");

            Rect walkable = WaxEnvironmentLayout.FloorWalkableBoundsXZ;
            Rect deskObstacle = WaxEnvironmentLayout.DeskObstacleBoundsXZ;
            Rect deskFootprint = WaxEnvironmentLayout.DeskFootprintXZ;
            Vector2 spawnClamped = WaxFirstPersonInteractions.ClampFloorPosition(spawn);
            Require(spawnClamped == spawn,
                $"300 出現位置が床の歩行可能範囲外または机障害物内です: {spawn} -> {spawnClamped}");

            Vector2[] probes =
            {
                spawn,
                WaxEnvironmentLayout.DeskCenterXZ,
                Vector2.zero,
                new(walkable.xMin - 500f, walkable.yMin - 500f),
                new(walkable.xMax + 500f, walkable.yMax + 500f),
            };
            for (int i = 0; i < probes.Length; i++)
            {
                Vector2 clamped = WaxFirstPersonInteractions.ClampFloorPosition(probes[i]);
                Require(clamped.x >= walkable.xMin && clamped.x <= walkable.xMax
                    && clamped.y >= walkable.yMin && clamped.y <= walkable.yMax,
                    $"300 床クランプ結果が歩行範囲外です: {probes[i]} -> {clamped}");
                Require(!WaxFirstPersonInteractions.IsStrictlyInside(clamped, deskObstacle),
                    $"300 床クランプ結果が机障害物内に侵入しています: {probes[i]} -> {clamped}");
                Require(!WaxFirstPersonInteractions.IsStrictlyInside(clamped, deskFootprint),
                    $"300 床クランプ結果が机天板上に載っています: {probes[i]} -> {clamped}");
            }

            var (yaw, pitch) = WaxFirstPersonInteractions.LookAtAngles(eye, WaxEnvironmentLayout.FirstPersonInitialLookTarget);
            Vector2 steppedTowardDesk = WaxFirstPersonInteractions.StepFirstPersonFloor(spawn, yaw, 0f, 1f, 5f);
            Require(!WaxFirstPersonInteractions.IsStrictlyInside(steppedTowardDesk, deskObstacle)
                && !WaxFirstPersonInteractions.IsStrictlyInside(steppedTowardDesk, deskFootprint),
                $"300 机に向かって前進した際に机上に侵入しました: {steppedTowardDesk}");
            Require(pitch > 0f && pitch < 75f,
                $"300 初期視点ピッチが作業面を見下ろす角度ではありません: {pitch}");
            float reachDistance = Vector3.Distance(eye, WaxEnvironmentLayout.FirstPersonInitialLookTarget);
            Require(reachDistance <= WaxFirstPersonInteractions.InteractionReachMm,
                $"300 出現位置から作業面中心までの距離が操作リーチを超えています: {reachDistance:F1} > {WaxFirstPersonInteractions.InteractionReachMm:F1}");

            onJudgmentLine?.Invoke("PASS 300 一人称出現位置・目線高さ(床1600mm/天板850mm)・机上侵入禁止・初期視線");
        }
    }
}
#endif
