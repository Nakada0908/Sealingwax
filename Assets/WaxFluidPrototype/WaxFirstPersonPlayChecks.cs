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
    internal static class WaxFirstPersonPlayChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("実プレイモード切替・対象対応表・ステップ連動ヒント", 0f) == true) yield break;

            CheckPlayModeTransitions(onJudgmentLine);
            CheckTargetActionBindings(onJudgmentLine);
            CheckStepLinkedPrompts(onJudgmentLine);
            CheckFirstPersonBoundsAndConstants(onJudgmentLine);
        }

        private static void CheckPlayModeTransitions(Action<string> onJudgmentLine)
        {
            Require(WaxPlayModeState.ModeCount == 3,
                $"299 ModeCount が 3 ではありません: {WaxPlayModeState.ModeCount}");
            Require(WaxPlayModeState.Label(WaxPlayMode.PressTrial) == "押印試験",
                $"299 PressTrial ラベルが不一致です: {WaxPlayModeState.Label(WaxPlayMode.PressTrial)}");
            Require(WaxPlayModeState.Label(WaxPlayMode.MeltingTrial) == "溶かす試験",
                $"299 MeltingTrial ラベルが不一致です: {WaxPlayModeState.Label(WaxPlayMode.MeltingTrial)}");
            Require(WaxPlayModeState.Label(WaxPlayMode.FirstPersonPlay) == "実プレイ",
                $"299 FirstPersonPlay ラベルが不一致です: {WaxPlayModeState.Label(WaxPlayMode.FirstPersonPlay)}");

            var state = new WaxPlayModeState();
            Require(state.Current == WaxPlayMode.PressTrial && !state.IsFirstPerson,
                $"299 初期モードが PressTrial ではありません: {state.Current}");
            Require(!state.TryTransitionTo(WaxPlayMode.PressTrial),
                "299 同モード PressTrial への遷移が false になりませんでした。");

            Require(state.TryTransitionTo(WaxPlayMode.FirstPersonPlay)
                && state.Current == WaxPlayMode.FirstPersonPlay
                && state.IsFirstPerson,
                $"299 PressTrial → FirstPersonPlay へ遷移できませんでした: {state.Current}");
            Require(!state.TryTransitionTo(WaxPlayMode.FirstPersonPlay),
                "299 同モード FirstPersonPlay への遷移が false になりませんでした。");

            Require(state.TryTransitionTo(WaxPlayMode.MeltingTrial)
                && state.Current == WaxPlayMode.MeltingTrial
                && !state.IsFirstPerson,
                $"299 FirstPersonPlay → MeltingTrial へ戻れませんでした: {state.Current}");
            Require(state.TryTransitionTo(WaxPlayMode.FirstPersonPlay)
                && state.IsFirstPerson,
                $"299 MeltingTrial → FirstPersonPlay へ遷移できませんでした: {state.Current}");
            Require(state.TryTransitionTo(WaxPlayMode.PressTrial)
                && state.Current == WaxPlayMode.PressTrial
                && !state.IsFirstPerson,
                $"299 FirstPersonPlay → PressTrial へ戻れませんでした: {state.Current}");

            bool unknownThrew = false;
            try
            {
                state.TryTransitionTo((WaxPlayMode)999);
            }
            catch (ArgumentOutOfRangeException)
            {
                unknownThrew = true;
            }
            Require(unknownThrew, "299 未知の WaxPlayMode への遷移が例外を投げませんでした。");

            onJudgmentLine?.Invoke("PASS 299 実プレイモード列挙・遷移・冪等性・未知値ガード");
        }

        private static void CheckTargetActionBindings(Action<string> onJudgmentLine)
        {
            var bindings = WaxFirstPersonInteractions.Bindings;
            Require(bindings != null && bindings.Length >= 4,
                "299 対象→操作の対応表に必須4種が足りません。");

            var seen = new HashSet<WaxInteractTarget>();
            for (int i = 0; i < bindings.Length; i++)
            {
                var entry = bindings[i];
                Require(entry.Target != WaxInteractTarget.None,
                    "299 対応表に None が含まれています。");
                Require(seen.Add(entry.Target),
                    $"299 対応表に対象 {entry.Target} が重複登録されています。");
                Require(!string.IsNullOrWhiteSpace(entry.DisplayName),
                    $"299 対象 {entry.Target} の表示名が空です。");
            }

            (WaxInteractTarget target, WaxInteractAction expected)[] required =
            {
                (WaxInteractTarget.TrayOrSpoon, WaxInteractAction.LoadBead),
                (WaxInteractTarget.WorkMat, WaxInteractAction.StartPress),
                (WaxInteractTarget.StampHead, WaxInteractAction.ReleaseHead),
                (WaxInteractTarget.ResetStation, WaxInteractAction.Reset),
                (WaxInteractTarget.Furnace, WaxInteractAction.None),
            };
            for (int i = 0; i < required.Length; i++)
            {
                var (target, expected) = required[i];
                Require(WaxFirstPersonInteractions.TryGetBinding(target, out var binding),
                    $"299 対応表に対象 {target} が存在しません。");
                Require(binding.Action == expected && WaxFirstPersonInteractions.ActionFor(target) == expected,
                    $"299 対象 {target} の操作が想定({expected})と異なります: {binding.Action}");
            }

            WaxInteractTarget[] unknownTargets =
            {
                WaxInteractTarget.None,
                (WaxInteractTarget)999,
                (WaxInteractTarget)(-1),
            };
            var context = new WaxInteractContext(
                WaxWorkStep.LoadBeads, canLoadBead: true, hasPouredWax: true,
                isHeadPressed: true, canReleaseHead: true, canReset: true);
            for (int i = 0; i < unknownTargets.Length; i++)
            {
                var unknown = unknownTargets[i];
                Require(!WaxFirstPersonInteractions.TryGetBinding(unknown, out _),
                    $"299 未知の対象 {unknown} で TryGetBinding が true になりました。");
                Require(WaxFirstPersonInteractions.ActionFor(unknown) == WaxInteractAction.None,
                    $"299 未知の対象 {unknown} で操作なしになりませんでした。");
                WaxTargetPrompt prompt = WaxFirstPersonInteractions.ResolvePrompt(unknown, context);
                Require(!prompt.HasTarget && prompt.ExecutableAction == WaxInteractAction.None,
                    $"299 未知の対象 {unknown} のプロンプトが空になりませんでした。");
            }

            onJudgmentLine?.Invoke("PASS 299 対象→操作の対応表が必須4種を含み、未知の対象では操作なし");
        }

        private static void CheckStepLinkedPrompts(Action<string> onJudgmentLine)
        {
            // トレイ／スプーン × 入れる（装填可）
            WaxTargetPrompt loadOk = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.TrayOrSpoon,
                new WaxInteractContext(WaxWorkStep.LoadBeads, true, false, false, false, true));
            Require(loadOk.HasTarget
                && loadOk.ExecutableAction == WaxInteractAction.LoadBead
                && loadOk.ActionText.Contains("E：ワックスを1粒入れる"),
                $"299 トレイ×入れる(可)のヒントが不正です: {loadOk.FormatSingleLine()}");

            // トレイ／スプーン × 入れる（装填不可）
            WaxTargetPrompt loadNg = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.TrayOrSpoon,
                new WaxInteractContext(WaxWorkStep.LoadBeads, false, false, false, false, true));
            Require(loadNg.HasTarget && loadNg.ExecutableAction == WaxInteractAction.None,
                $"299 トレイ×入れる(不可)で操作が実行可能になっています: {loadNg.FormatSingleLine()}");

            // トレイ／スプーン × 注ぐ（連続操作は E 化せずパネル案内）
            WaxTargetPrompt spoonPour = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.TrayOrSpoon,
                new WaxInteractContext(WaxWorkStep.Pour, true, false, false, false, true));
            Require(spoonPour.HasTarget
                && spoonPour.ExecutableAction == WaxInteractAction.None
                && spoonPour.ActionText.Contains("パネルで調整"),
                $"299 スプーン×注ぐがパネル調整ヒントになりませんでした: {spoonPour.FormatSingleLine()}");

            // 作業マット × 押す（蝋あり・未押印）
            WaxTargetPrompt matPress = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.WorkMat,
                new WaxInteractContext(WaxWorkStep.Press, false, true, false, false, true));
            Require(matPress.HasTarget
                && matPress.ExecutableAction == WaxInteractAction.StartPress
                && matPress.ActionText.Contains("E：押す"),
                $"299 作業マット×押す(蝋あり)のヒントが不正です: {matPress.FormatSingleLine()}");

            // 作業マット × 入れる（蝋なし）
            WaxTargetPrompt matEmpty = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.WorkMat,
                new WaxInteractContext(WaxWorkStep.LoadBeads, false, false, false, false, true));
            Require(matEmpty.HasTarget && matEmpty.ExecutableAction == WaxInteractAction.None,
                $"299 作業マット×蝋なしで操作が実行可能になっています: {matEmpty.FormatSingleLine()}");

            // ヘッド × 冷やす（押印中・離型不可）
            WaxTargetPrompt headCool = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.StampHead,
                new WaxInteractContext(WaxWorkStep.Cool, false, true, true, false, true));
            Require(headCool.HasTarget && headCool.ExecutableAction == WaxInteractAction.None,
                $"299 ヘッド×冷やす(離型不可)で操作が実行可能になっています: {headCool.FormatSingleLine()}");

            // ヘッド × 外す（押印中・離型可）
            WaxTargetPrompt headRelease = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.StampHead,
                new WaxInteractContext(WaxWorkStep.Release, false, true, true, true, true));
            Require(headRelease.HasTarget
                && headRelease.ExecutableAction == WaxInteractAction.ReleaseHead
                && headRelease.ActionText.Contains("E：ヘッドを外す"),
                $"299 ヘッド×外す(離型可)のヒントが不正です: {headRelease.FormatSingleLine()}");

            // ヘッド × 押す（未押印）
            WaxTargetPrompt headIdle = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.StampHead,
                new WaxInteractContext(WaxWorkStep.Press, false, true, false, false, true));
            Require(headIdle.HasTarget
                && headIdle.ExecutableAction == WaxInteractAction.None
                && headIdle.ActionText.Contains("パネルで調整"),
                $"299 ヘッド×未押印がパネル調整ヒントになりませんでした: {headIdle.FormatSingleLine()}");

            // リセット台 × リセット可
            WaxTargetPrompt resetOk = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.ResetStation,
                new WaxInteractContext(WaxWorkStep.Melt, false, false, false, false, true));
            Require(resetOk.HasTarget
                && resetOk.ExecutableAction == WaxInteractAction.Reset
                && resetOk.ActionText.Contains("E：リセット"),
                $"299 リセット台のヒントが不正です: {resetOk.FormatSingleLine()}");

            // 炉 × 溶かす（パネル案内）
            WaxTargetPrompt furnaceMelt = WaxFirstPersonInteractions.ResolvePrompt(
                WaxInteractTarget.Furnace,
                new WaxInteractContext(WaxWorkStep.Melt, false, false, false, false, true));
            Require(furnaceMelt.HasTarget
                && furnaceMelt.ExecutableAction == WaxInteractAction.None
                && furnaceMelt.ActionText.Contains("パネルで調整"),
                $"299 炉×溶かすがパネル調整ヒントになりませんでした: {furnaceMelt.FormatSingleLine()}");

            onJudgmentLine?.Invoke("PASS 299 流れのステップと対象の組み合わせでヒント文言と実行可否が決まる");
        }

        private static void CheckFirstPersonBoundsAndConstants(Action<string> onJudgmentLine)
        {
            Require(WaxFirstPersonInteractions.EyeHeightMm > 0f,
                $"299 EyeHeightMm が正ではありません: {WaxFirstPersonInteractions.EyeHeightMm}");
            Require(WaxFirstPersonInteractions.InteractionReachMm > 0f,
                $"299 InteractionReachMm が正ではありません: {WaxFirstPersonInteractions.InteractionReachMm}");

            Rect room = WaxPlayerMovement.RoomBounds;
            Vector2[] probes =
            {
                WaxPlayerMovement.DefaultPosition,
                WaxFirstPersonInteractions.WorkbenchCoreObstacle.center,
                WaxFirstPersonInteractions.FurnaceObstacle.center,
                new(room.xMin - 20f, room.yMin - 20f),
                new(room.xMax + 20f, room.yMax + 20f),
            };
            for (int i = 0; i < probes.Length; i++)
            {
                Vector2 clamped = WaxFirstPersonInteractions.ClampFirstPersonPosition(probes[i]);
                Require(clamped.x >= room.xMin && clamped.x <= room.xMax
                    && clamped.y >= room.yMin && clamped.y <= room.yMax,
                    $"299 一人称クランプ結果が部屋の範囲外です: {probes[i]} -> {clamped}");
                Require(!WaxFirstPersonInteractions.IsStrictlyInside(clamped, WaxFirstPersonInteractions.WorkbenchCoreObstacle),
                    $"299 一人称クランプ結果が作業台中心にめり込んでいます: {probes[i]} -> {clamped}");
                Require(!WaxFirstPersonInteractions.IsStrictlyInside(clamped, WaxFirstPersonInteractions.FurnaceObstacle),
                    $"299 一人称クランプ結果が炉にめり込んでいます: {probes[i]} -> {clamped}");
            }

            Vector2 defaultClamped = WaxFirstPersonInteractions.ClampFirstPersonPosition(WaxPlayerMovement.DefaultPosition);
            Require(defaultClamped == WaxPlayerMovement.DefaultPosition,
                $"299 初期位置が一人称の移動可能範囲外です: {WaxPlayerMovement.DefaultPosition} -> {defaultClamped}");

            onJudgmentLine?.Invoke("PASS 299 一人称視点定数・移動範囲・障害物押し出しの整合");
        }
    }

    public sealed partial class WaxFluidDemo
    {
        private const float BootCheckTolerance = 1e-3f;

        private readonly struct FirstPersonBootSnapshot
        {
            internal readonly WaxPlayMode Mode;
            internal readonly WaxFirstPersonCameraMode CameraMode;
            internal readonly bool Orthographic;
            internal readonly float FieldOfView;
            internal readonly float NearClipPlane;
            internal readonly float FarClipPlane;
            internal readonly Vector3 CameraPosition;
            internal readonly Quaternion CameraRotation;
            internal readonly float Yaw;
            internal readonly float Pitch;
            internal readonly Vector2 PositionXZ;
            internal readonly bool ZonesVisible;
            internal readonly bool PlayerAvatarVisible;
            internal readonly bool CursorLocked;
            internal readonly WaxTargetPrompt Prompt;

            internal FirstPersonBootSnapshot(WaxFluidDemo demo)
            {
                Mode = demo.playMode.Current;
                CameraMode = demo.playMode.FirstPersonCameraMode;
                Orthographic = demo.demoCamera.orthographic;
                FieldOfView = demo.demoCamera.fieldOfView;
                NearClipPlane = demo.demoCamera.nearClipPlane;
                FarClipPlane = demo.demoCamera.farClipPlane;
                CameraPosition = demo.demoCamera.transform.position;
                CameraRotation = demo.demoCamera.transform.rotation;
                Yaw = demo.firstPersonYaw;
                Pitch = demo.firstPersonPitch;
                PositionXZ = demo.firstPersonPosition;
                ZonesVisible = demo.workbenchStage.ZonesVisible;
                PlayerAvatarVisible = demo.workbenchStage.PlayerAvatarVisible;
                CursorLocked = demo.firstPersonCursorLocked;
                Prompt = demo.firstPersonTargetPrompt;
            }
        }

        // 項目318：起動初期化で FirstPersonPlay・座り視点カメラ・ゾーン非表示が適用され、切替時状態と一致することを検証する。
        internal static IEnumerable<object> RunBootRealPlayChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("起動時実プレイ初期化（FirstPersonPlay・座り視点・ゾーン非表示・切替一致）", 0f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "318 Compute Shader と GPU インスタンシングが必要です。");
            var computeShader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var particle = AssetDatabase.LoadAssetAtPath<Shader>("Assets/WaxFluidPrototype/WaxParticles.shader");
            var lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Require(computeShader != null && particle != null && lit != null && particle.isSupported,
                "318 起動検証に必要なシェーダーが見つからないか非対応です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            Scene previewScene = EditorSceneManager.NewPreviewScene();
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                Require(previewScene.IsValid() && previewScene.isLoaded,
                    "318 検証用の一時プレビューシーンを作成できませんでした。");
                var save = new WaxProductSave(Path.Combine(tempDir, WaxProductSave.FileName));

                // 検証1：既定起動（meltingMode=false）が FirstPersonPlay・座り視点・ゾーン非表示で始まり、切替直後と一致する。
                var host1 = new GameObject("318 boot real play check") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(host1, previewScene);
                host1.SetActive(false);
                var demo1 = host1.AddComponent<WaxFluidDemo>();
                try
                {
                    demo1.fluidShader = computeShader;
                    demo1.particleShader = particle;
                    demo1.litShader = lit;
                    demo1.particleResolution = WaxParticleResolution.Standard;
                    demo1.InitializeRuntime(save);

                    VerifySeatedFirstPersonBootState(demo1, "318 既定起動");
                    Require(demo1.firstPersonTargetPrompt.HasTarget,
                        "318 既定起動直後にステップ連動ヒント（対象プロンプト）が更新されていません。");
                    var bootSnapshot = new FirstPersonBootSnapshot(demo1);

                    // 押印試験へ切替 → 試験モード側状態を確認。
                    demo1.SelectPlayMode(WaxPlayMode.PressTrial);
                    Require(demo1.playMode.Current == WaxPlayMode.PressTrial && !demo1.IsFirstPersonMode,
                        $"318 押印試験への切替に失敗しました: {demo1.playMode.Current}");
                    Require(demo1.demoCamera.orthographic,
                        "318 押印試験へ切替後にカメラが平行投影に戻っていません。");
                    Require(demo1.workbenchStage.ZonesVisible && demo1.workbenchStage.PlayerAvatarVisible,
                        "318 押印試験へ切替後にゾーンまたはプレイヤーアバターが再表示されていません。");
                    Require(!demo1.firstPersonCursorLocked && !demo1.firstPersonTargetPrompt.HasTarget,
                        "318 押印試験へ切替後にカーソルロックまたはプロンプトが解除されていません。");

                    // 実プレイへ復帰 → 起動直後と完全一致。
                    demo1.SelectPlayMode(WaxPlayMode.FirstPersonPlay);
                    var switchedSnapshot = new FirstPersonBootSnapshot(demo1);
                    RequireBootMatchesSwitched(bootSnapshot, switchedSnapshot);

                    // 溶かす試験への切替と実プレイへの再復帰も確認。
                    demo1.SelectPlayMode(WaxPlayMode.MeltingTrial);
                    Require(demo1.playMode.Current == WaxPlayMode.MeltingTrial && demo1.meltingMode,
                        $"318 溶かす試験への切替に失敗しました: mode={demo1.playMode.Current}, meltingMode={demo1.meltingMode}");
                    Require(demo1.demoCamera.orthographic && demo1.workbenchStage.ZonesVisible,
                        "318 溶かす試験へ切替後の平行投影またはゾーン表示が不正です。");

                    demo1.SelectPlayMode(WaxPlayMode.FirstPersonPlay);
                    Require(demo1.playMode.IsSeatedFirstPerson
                        && !demo1.workbenchStage.ZonesVisible
                        && !demo1.workbenchStage.PlayerAvatarVisible,
                        "318 溶かす試験からの実プレイ再復帰状態が不正です。");
                }
                finally
                {
                    demo1.SetFirstPersonCursorLock(false);
                    demo1.ReleaseResources();
                    UnityEngine.Object.DestroyImmediate(host1);
                }

                onJudgmentLine?.Invoke(
                    "PASS 318 既定起動で FirstPersonPlay・座り視点カメラ・ゾーン非表示・カーソル/ヒントが切替直後と一致（押印/溶かす試験の往復確認済み）");
                yield return null;

                if (reportProgress?.Invoke("meltingMode=true 起動経路での FirstPersonPlay 初期化確認", 0.6f) == true)
                    yield break;

                // 検証2：meltingMode=true の起動経路でも試験モードへ逸れず FirstPersonPlay になる。
                var host2 = new GameObject("318 boot melting flag check") { hideFlags = HideFlags.HideAndDontSave };
                SceneManager.MoveGameObjectToScene(host2, previewScene);
                host2.SetActive(false);
                var demo2 = host2.AddComponent<WaxFluidDemo>();
                try
                {
                    demo2.fluidShader = computeShader;
                    demo2.particleShader = particle;
                    demo2.litShader = lit;
                    demo2.particleResolution = WaxParticleResolution.Standard;
                    demo2.meltingMode = true;
                    demo2.InitializeRuntime(save);

                    Require(demo2.meltingMode,
                        "318 meltingMode フラグ自体が起動時に失われています。");
                    VerifySeatedFirstPersonBootState(demo2, "318 meltingMode=true 起動");
                }
                finally
                {
                    demo2.SetFirstPersonCursorLock(false);
                    demo2.ReleaseResources();
                    UnityEngine.Object.DestroyImmediate(host2);
                }

                onJudgmentLine?.Invoke(
                    "PASS 318 meltingMode=true 起動経路でもフラグを保持したまま FirstPersonPlay・座り視点・ゾーン非表示で初期化");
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

        private static void VerifySeatedFirstPersonBootState(WaxFluidDemo demo, string label)
        {
            Require(demo.playMode.Current == WaxPlayMode.FirstPersonPlay && demo.IsFirstPersonMode,
                $"{label} の初期モードが FirstPersonPlay ではありません: {demo.playMode.Current}");
            Require(demo.playMode.FirstPersonCameraMode == WaxFirstPersonCameraMode.Seated
                && demo.playMode.IsSeatedFirstPerson
                && !demo.playMode.IsFreeWalkFirstPerson,
                $"{label} の初期カメラモードが Seated ではありません: {demo.playMode.FirstPersonCameraMode}");

            Require(demo.demoCamera != null && !demo.demoCamera.orthographic,
                $"{label} でカメラが透視投影（一人称）になっていません。");
            Require(Mathf.Abs(demo.demoCamera.fieldOfView - WaxFirstPersonInteractions.FirstPersonFovDegrees) <= BootCheckTolerance
                && Mathf.Abs(demo.demoCamera.nearClipPlane - WaxFirstPersonInteractions.FirstPersonNearClipMm) <= BootCheckTolerance
                && Mathf.Abs(demo.demoCamera.farClipPlane - WaxFirstPersonInteractions.FirstPersonFarClipMm) <= BootCheckTolerance,
                $"{label} のカメラ投影パラメータが定数と不一致です: fov={demo.demoCamera.fieldOfView}, near={demo.demoCamera.nearClipPlane}, far={demo.demoCamera.farClipPlane}");

            Vector3 expectedEye = demo.transform.TransformPoint(WaxFirstPersonInteractions.SeatedEyeWorldPosition(demo.activeLayout));
            Require(Vector3.Distance(demo.demoCamera.transform.position, expectedEye) <= BootCheckTolerance,
                $"{label} のカメラ位置が座り視点目線位置と不一致です: {demo.demoCamera.transform.position} vs {expectedEye}");

            var (expectedYaw, expectedPitch) = WaxFirstPersonInteractions.SeatedDefaultLookAngles(demo.activeLayout);
            Require(Mathf.Abs(Mathf.DeltaAngle(demo.firstPersonYaw, expectedYaw)) <= BootCheckTolerance
                && Mathf.Abs(demo.firstPersonPitch - expectedPitch) <= BootCheckTolerance,
                $"{label} の視線角が座り視点基準角と不一致です: yaw={demo.firstPersonYaw}, pitch={demo.firstPersonPitch} vs ({expectedYaw}, {expectedPitch})");
            Quaternion expectedRotation = Quaternion.Euler(expectedPitch, expectedYaw, 0f);
            Require(Quaternion.Angle(demo.demoCamera.transform.rotation, expectedRotation) <= BootCheckTolerance,
                $"{label} のカメラ回転が座り視点基準角と不一致です: {demo.demoCamera.transform.rotation.eulerAngles} vs {expectedRotation.eulerAngles}");

            Require(demo.workbenchStage != null
                && !demo.workbenchStage.ZonesVisible
                && !demo.workbenchStage.PlayerAvatarVisible,
                $"{label} でゾーンまたはプレイヤーアバターが非表示になっていません。");
            Require(!demo.firstPersonCursorLocked,
                $"{label} で一人称カーソルが常時表示・非ロックになっていません（項目376の前提）。");

            Vector2 expectedSpawn = WaxFirstPersonInteractions.ClampFloorPosition(WaxEnvironmentLayout.FirstPersonSpawnXZ);
            Require(Vector2.Distance(demo.firstPersonPosition, expectedSpawn) <= BootCheckTolerance,
                $"{label} の一人称初期位置が不一致です: {demo.firstPersonPosition} vs {expectedSpawn}");
        }

        private static void RequireBootMatchesSwitched(FirstPersonBootSnapshot boot, FirstPersonBootSnapshot switched)
        {
            Require(boot.Mode == switched.Mode && boot.CameraMode == switched.CameraMode,
                $"318 モードが一致しません: boot=({boot.Mode},{boot.CameraMode}) vs switched=({switched.Mode},{switched.CameraMode})");
            Require(boot.Orthographic == switched.Orthographic
                && Mathf.Abs(boot.FieldOfView - switched.FieldOfView) <= BootCheckTolerance
                && Mathf.Abs(boot.NearClipPlane - switched.NearClipPlane) <= BootCheckTolerance
                && Mathf.Abs(boot.FarClipPlane - switched.FarClipPlane) <= BootCheckTolerance,
                "318 起動直後と切替直後でカメラ投影設定が一致しません。");
            Require(Vector3.Distance(boot.CameraPosition, switched.CameraPosition) <= BootCheckTolerance
                && Quaternion.Angle(boot.CameraRotation, switched.CameraRotation) <= BootCheckTolerance,
                $"318 起動直後と切替直後でカメラ姿勢が一致しません: pos {boot.CameraPosition} vs {switched.CameraPosition}");
            Require(Mathf.Abs(Mathf.DeltaAngle(boot.Yaw, switched.Yaw)) <= BootCheckTolerance
                && Mathf.Abs(boot.Pitch - switched.Pitch) <= BootCheckTolerance
                && Vector2.Distance(boot.PositionXZ, switched.PositionXZ) <= BootCheckTolerance,
                "318 起動直後と切替直後で視線角または初期位置が一致しません。");
            Require(boot.ZonesVisible == switched.ZonesVisible
                && boot.PlayerAvatarVisible == switched.PlayerAvatarVisible
                && boot.CursorLocked == switched.CursorLocked,
                "318 起動直後と切替直後でゾーン表示・アバター表示・カーソルロック状態が一致しません。");
            Require(boot.Prompt.Target == switched.Prompt.Target
                && boot.Prompt.TargetName == switched.Prompt.TargetName
                && boot.Prompt.ActionText == switched.Prompt.ActionText
                && boot.Prompt.ExecutableAction == switched.Prompt.ExecutableAction,
                $"318 起動直後と切替直後でプロンプトが一致しません: '{boot.Prompt.FormatSingleLine()}' vs '{switched.Prompt.FormatSingleLine()}'");
        }

        // 項目370：アトリエ起動直後（新規開始・ショップ復帰相当）の作業フローが「入れる（LoadBeads）」であり、
        // 項目366 Canvas UI の初期パネルも「入れる」であることを検証する。試作シーン（WaxFluidTrial）は非影響。
        internal static IEnumerable<object> RunAtelierBootWorkStepChecks(
            Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("アトリエ新規開始直後の開始工程LoadBeadsとCanvas初期パネル", 0f) == true)
                yield break;

            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsInstancing,
                "370 Compute Shader と GPU インスタンシングが必要です。");

            CursorLockMode savedLockState = Cursor.lockState;
            bool savedCursorVisible = Cursor.visible;
            string tempDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                // 1. 新規開始相当（空セーブ）で Atelier.unity を起動
                var freshSave = new WaxProductSave(Path.Combine(tempDir, "fresh-save.json"));
                VerifyAtelierBootIsLoadBeads(freshSave, "370 新規開始");
                onJudgmentLine?.Invoke("PASS 370 Atelier 新規開始直後の作業フローは LoadBeads（入れる）・Canvas UI 初期パネルも LoadBeads 単独表示");
                yield return null;

                if (reportProgress?.Invoke("ショップ復帰相当セーブでのAtelier再読込と試作シーン非影響確認", 0.5f) == true)
                    yield break;

                // 2. ショップから戻った時相当（所持金変動・モールド購入・完成品・在庫ありのセーブ）で Atelier.unity を再読込
                var shopReturnSave = new WaxProductSave(Path.Combine(tempDir, "shop-return-save.json"));
                var shopReturnState = new WaxProductState
                {
                    MoneyYen = 1200,
                    GameTimeSeconds = 42,
                    OwnedMouldIds = { "heart" },
                    Lots =
                    {
                        new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                            WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                            WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    },
                    FinishedPieces =
                    {
                        new WaxFinishedPiece
                        {
                            PieceId = 1,
                            HeadId = "default",
                            SizeMm = 25f,
                            ColourTotals = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 5000),
                            ParticleCount = 5000,
                            Location = WaxPieceLocation.Hand,
                            CreatedSeq = 1,
                        },
                    },
                    NextLotId = 2,
                    NextPieceId = 2,
                    NextTransactionId = 2,
                };
                shopReturnSave.Save(shopReturnState);
                VerifyAtelierBootIsLoadBeads(shopReturnSave, "370 ショップ復帰");
                onJudgmentLine?.Invoke("PASS 370 Atelier ショップ復帰相当の再読込直後も LoadBeads（入れる）・Canvas UI 初期パネルも LoadBeads 単独表示");
                yield return null;

                // 3. 試作シーン（WaxFluidTrial.unity）では meltingMode を強制しないこと
                Scene trialScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.TrialScenePath);
                try
                {
                    Require(trialScene.IsValid() && trialScene.isLoaded,
                        $"370 試作シーンを開けませんでした: {WaxAtelierSceneChecks.TrialScenePath}");
                    WaxFluidDemo trialDemo = FindDemoInScene(trialScene);
                    Require(trialDemo != null,
                        $"370 試作シーンに WaxFluidDemo が見つかりません: {WaxAtelierSceneChecks.TrialScenePath}");
                    Require(trialDemo.IsTrialScene,
                        $"370 試作シーンの IsTrialScene が false です: scene='{trialDemo.gameObject.scene.name}'");
                    Require(!trialDemo.ShouldStartInMeltingMode(),
                        "370 試作シーン（WaxFluidTrial）で meltingMode 強制開始が有効になっています。");
                }
                finally
                {
                    if (trialScene.IsValid())
                        EditorSceneManager.ClosePreviewScene(trialScene);
                }

                onJudgmentLine?.Invoke("PASS 370 試作シーン（WaxFluidTrial）は IsTrialScene=true で開始モード強制の対象外");
            }
            finally
            {
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, true);
            }
        }

        private static void VerifyAtelierBootIsLoadBeads(WaxProductSave save, string label)
        {
            Scene atelierScene = EditorSceneManager.OpenPreviewScene(WaxAtelierSceneChecks.AtelierScenePath);
            WaxFluidDemo demo = null;
            try
            {
                Require(atelierScene.IsValid() && atelierScene.isLoaded,
                    $"{label} Atelier シーンを開けませんでした: {WaxAtelierSceneChecks.AtelierScenePath}");
                demo = FindDemoInScene(atelierScene);
                Require(demo != null,
                    $"{label} Atelier シーンに WaxFluidDemo が見つかりません。");
                Require(demo.gameObject.scene.name == "Atelier" && !demo.IsTrialScene,
                    $"{label} シーン判定が不正です: scene='{demo.gameObject.scene.name}', IsTrialScene={demo.IsTrialScene}");

                demo.particleResolution = WaxParticleResolution.Standard;
                demo.InitializeRuntime(save);

                Require(demo.meltingMode, $"{label} meltingMode が true で初期化されていません。");
                Require(!demo.fluid.IsPresetWax, $"{label} 試験プリセット蝋（IsPresetWax）が残っています。");
                Require(demo.fluid.Count == 0 && demo.fluid.NormalPouredCount == 0 && demo.beadMelting.LoadedBeadCount == 0,
                    $"{label} 起動直後に粒子または仕込みビーズが存在します: count={demo.fluid.Count}, poured={demo.fluid.NormalPouredCount}, beads={demo.beadMelting.LoadedBeadCount}");
                Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads
                    && demo.workFlow.CurrentLabel == "入れる",
                    $"{label} 起動直後の工程が LoadBeads（入れる）ではありません: {demo.workFlow.CurrentStep} ({demo.workFlow.CurrentLabel})");

                // 毎フレームの観測を繰り返しても LoadBeads のまま維持されること。
                for (int i = 0; i < 3; i++)
                {
                    demo.UpdateWorkFlow();
                    Require(demo.workFlow.CurrentStep == WaxWorkStep.LoadBeads,
                        $"{label} UpdateWorkFlow({i + 1}回目) 後に工程が LoadBeads から逸脱しました: {demo.workFlow.CurrentStep}");
                }

                // 項目366 Canvas UI の初期表示・工程パネルも LoadBeads 単独アクティブであること。
                Require(demo.ShouldShowPlayCanvas && !demo.ShouldDrawProductionImGui
                    && demo.playCanvasUi != null && demo.playCanvasUi.IsVisible,
                    $"{label} 実プレイ Canvas UI が初期表示状態になっていません。");
                Require(demo.playCanvasUi.ActivePanelState == WaxAtelierGuideState.LoadBeads,
                    $"{label} Canvas UI の初期パネル状態が LoadBeads ではありません: {demo.playCanvasUi.ActivePanelState}");
                Require(demo.playCanvasUi.ActiveStepPanelCount() == 1,
                    $"{label} Canvas UI で同時に有効な工程パネルが1件ではありません: {demo.playCanvasUi.ActiveStepPanelCount()}");
                GameObject loadPanel = demo.playCanvasUi.GetStepPanel(WaxAtelierGuideState.LoadBeads);
                Require(loadPanel != null && loadPanel.activeSelf,
                    $"{label} Canvas UI の LoadBeads パネルがアクティブになっていません。");

                string expectedStepName = $"工程：{WaxOperationGuide.GetAtelierGuide(WaxAtelierGuideState.LoadBeads).StateLabel}";
                string expectedNext = WaxOperationGuide.FormatAtelierNextAction(WaxWorkStep.LoadBeads, demo.fluid.PressFrame.HasValue);
                Require(demo.playCanvasUi.CurrentStepNameText == expectedStepName,
                    $"{label} Canvas UI の工程名表示が不一致です: '{demo.playCanvasUi.CurrentStepNameText}' vs '{expectedStepName}'");
                Require(demo.playCanvasUi.CurrentNextActionText == expectedNext,
                    $"{label} Canvas UI の次アクション案内文が不一致です: '{demo.playCanvasUi.CurrentNextActionText}' vs '{expectedNext}'");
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
        }

        private static WaxFluidDemo FindDemoInScene(Scene scene)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            for (int i = 0; i < roots.Length; i++)
            {
                WaxFluidDemo found = roots[i].GetComponentInChildren<WaxFluidDemo>(includeInactive: true);
                if (found != null) return found;
            }
            return null;
        }
    }
}
#endif
