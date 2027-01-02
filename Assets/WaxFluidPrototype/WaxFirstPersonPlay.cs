using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxPlayMode
    {
        PressTrial,
        MeltingTrial,
        FirstPersonPlay,
    }

    internal enum WaxFirstPersonCameraMode
    {
        Seated,
        FreeWalk,
    }

    internal sealed class WaxPlayModeState
    {
        internal const int ModeCount = 3;
        internal const WaxFirstPersonCameraMode DefaultFirstPersonCameraMode = WaxFirstPersonCameraMode.Seated;

        internal WaxPlayMode Current { get; private set; }
        internal WaxFirstPersonCameraMode FirstPersonCameraMode { get; private set; } = DefaultFirstPersonCameraMode;
        internal bool IsFirstPerson => Current == WaxPlayMode.FirstPersonPlay;
        internal bool IsSeatedFirstPerson => IsFirstPerson && FirstPersonCameraMode == WaxFirstPersonCameraMode.Seated;
        internal bool IsFreeWalkFirstPerson => IsFirstPerson && FirstPersonCameraMode == WaxFirstPersonCameraMode.FreeWalk;

        internal WaxPlayModeState(WaxPlayMode initial = WaxPlayMode.PressTrial)
        {
            ValidateMode(initial);
            Current = initial;
            FirstPersonCameraMode = DefaultFirstPersonCameraMode;
        }

        internal static string Label(WaxPlayMode mode) => mode switch
        {
            WaxPlayMode.PressTrial => "押印試験",
            WaxPlayMode.MeltingTrial => "溶かす試験",
            WaxPlayMode.FirstPersonPlay => "実プレイ",
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "未知のプレイモードです。"),
        };

        internal static string CameraModeLabel(WaxFirstPersonCameraMode cameraMode) => cameraMode switch
        {
            WaxFirstPersonCameraMode.Seated => "座り視点",
            WaxFirstPersonCameraMode.FreeWalk => "歩行",
            _ => throw new ArgumentOutOfRangeException(nameof(cameraMode), cameraMode, "未知のカメラモードです。"),
        };

        internal bool TryTransitionTo(WaxPlayMode next)
        {
            ValidateMode(next);
            if (Current == next) return false;
            Current = next;
            if (next == WaxPlayMode.FirstPersonPlay)
                FirstPersonCameraMode = DefaultFirstPersonCameraMode;
            return true;
        }

        internal bool TrySetFirstPersonCameraMode(WaxFirstPersonCameraMode cameraMode)
        {
            ValidateCameraMode(cameraMode);
            if (FirstPersonCameraMode == cameraMode) return false;
            FirstPersonCameraMode = cameraMode;
            return true;
        }

        private static void ValidateMode(WaxPlayMode mode)
        {
            if (mode != WaxPlayMode.PressTrial
                && mode != WaxPlayMode.MeltingTrial
                && mode != WaxPlayMode.FirstPersonPlay)
            {
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "未知のプレイモードです。");
            }
        }

        private static void ValidateCameraMode(WaxFirstPersonCameraMode cameraMode)
        {
            if (cameraMode != WaxFirstPersonCameraMode.Seated
                && cameraMode != WaxFirstPersonCameraMode.FreeWalk)
            {
                throw new ArgumentOutOfRangeException(nameof(cameraMode), cameraMode, "未知のカメラモードです。");
            }
        }
    }

    internal enum WaxInteractTarget
    {
        None = 0,
        TrayOrSpoon,
        WorkMat,
        StampHead,
        ResetStation,
        Furnace,
    }

    internal enum WaxInteractAction
    {
        None = 0,
        LoadBead,
        StartPress,
        ReleaseHead,
        Reset,
    }

    internal readonly struct WaxTargetActionBinding
    {
        internal readonly WaxInteractTarget Target;
        internal readonly string DisplayName;
        internal readonly WaxInteractAction Action;

        internal WaxTargetActionBinding(WaxInteractTarget target, string displayName, WaxInteractAction action)
        {
            Target = target;
            DisplayName = displayName;
            Action = action;
        }
    }

    internal readonly struct WaxInteractContext
    {
        internal readonly WaxWorkStep WorkStep;
        internal readonly bool CanLoadBead;
        internal readonly bool HasPouredWax;
        internal readonly bool IsHeadPressed;
        internal readonly bool CanReleaseHead;
        internal readonly bool CanReset;

        internal WaxInteractContext(
            WaxWorkStep workStep,
            bool canLoadBead,
            bool hasPouredWax,
            bool isHeadPressed,
            bool canReleaseHead,
            bool canReset)
        {
            WorkStep = workStep;
            CanLoadBead = canLoadBead;
            HasPouredWax = hasPouredWax;
            IsHeadPressed = isHeadPressed;
            CanReleaseHead = canReleaseHead;
            CanReset = canReset;
        }
    }

    internal readonly struct WaxTargetPrompt
    {
        internal readonly WaxInteractTarget Target;
        internal readonly string TargetName;
        internal readonly string ActionText;
        internal readonly WaxInteractAction ExecutableAction;

        internal bool HasTarget => Target != WaxInteractTarget.None && !string.IsNullOrEmpty(TargetName);

        internal WaxTargetPrompt(
            WaxInteractTarget target,
            string targetName,
            string actionText,
            WaxInteractAction executableAction)
        {
            Target = target;
            TargetName = targetName;
            ActionText = actionText;
            ExecutableAction = executableAction;
        }

        internal string FormatSingleLine()
            => HasTarget ? $"{TargetName}　|　{ActionText}" : string.Empty;
    }

    internal readonly struct WaxInteractTargetVolume
    {
        internal readonly WaxInteractTarget Target;
        internal readonly Bounds WorldBounds;

        internal WaxInteractTargetVolume(WaxInteractTarget target, Bounds worldBounds)
        {
            Target = target;
            WorldBounds = worldBounds;
        }
    }

    // 一人称モードの調整定数・データ駆動の対象→操作対応表・幾何レイキャスト・移動範囲。
    internal static class WaxFirstPersonInteractions
    {
        // 項目300：床に立つ成人の目線基準（床から1600mm＝机天板 DeskTopY の 850mm 上）。
        internal const float EyeHeightFromFloorMm = WaxEnvironmentLayout.EyeHeightFromFloorMm;
        internal const float EyeHeightMm = WaxEnvironmentLayout.EyeHeightAboveDeskMm;
        internal const float InteractionReachMm = 2000f;
        internal const float FirstPersonMoveSpeedMmPerSecond = 1200f;
        internal const float FirstPersonNearClipMm = 5f;
        internal const float FirstPersonFarClipMm = 10000f;
        internal const float FirstPersonFovDegrees = 58f;
        internal const float MouseSensitivityDegreesPerPixel = 0.18f;
        internal const float MinPitchDegrees = -80f;
        internal const float MaxPitchDegrees = 80f;
        // 項目313：座り視点の回転範囲（単一定数）。左右は基準角から ±90°（半球180°）、上下は全体のピッチ制限を使用。
        internal const float SeatedYawPanHalfRangeDegrees = 90f;
        internal const float SeatedMinPitchDegrees = MinPitchDegrees;
        internal const float SeatedMaxPitchDegrees = MaxPitchDegrees;
        // 項目370：座り視点ではプレイヤー操作によるカメラ回転を無効化し、基準姿勢（または工程カメラの姿勢）に固定する。
        internal const bool SeatedPlayerLookEnabled = false;
        internal const float WallMarginMm = 2f;

        internal static readonly Rect WalkableBounds = new(
            WaxPlayerMovement.RoomBounds.xMin + WallMarginMm,
            WaxPlayerMovement.RoomBounds.yMin + WallMarginMm,
            WaxPlayerMovement.RoomBounds.width - WallMarginMm * 2f,
            WaxPlayerMovement.RoomBounds.height - WallMarginMm * 2f);

        // 作業台中心（押印・注ぎ領域）と炉にめり込まないための除外矩形。
        internal static readonly Rect WorkbenchCoreObstacle = new(-16f, -10f, 32f, 26f);
        internal static readonly Rect FurnaceObstacle = new(-58f, 16f, 24f, 23f);

        internal static readonly WaxTargetActionBinding[] Bindings =
        {
            new(WaxInteractTarget.TrayOrSpoon, "トレイ／スプーン", WaxInteractAction.LoadBead),
            new(WaxInteractTarget.WorkMat, "作業マット", WaxInteractAction.StartPress),
            new(WaxInteractTarget.StampHead, "ヘッド", WaxInteractAction.ReleaseHead),
            new(WaxInteractTarget.ResetStation, "リセット台", WaxInteractAction.Reset),
            new(WaxInteractTarget.Furnace, "炉", WaxInteractAction.None),
        };

        internal static bool TryGetBinding(WaxInteractTarget target, out WaxTargetActionBinding binding)
        {
            for (int i = 0; i < Bindings.Length; i++)
            {
                if (Bindings[i].Target == target)
                {
                    binding = Bindings[i];
                    return true;
                }
            }
            binding = default;
            return false;
        }

        internal static WaxInteractAction ActionFor(WaxInteractTarget target)
            => TryGetBinding(target, out WaxTargetActionBinding binding) ? binding.Action : WaxInteractAction.None;

        internal static WaxTargetPrompt ResolvePrompt(WaxInteractTarget target, WaxInteractContext context)
        {
            if (!TryGetBinding(target, out WaxTargetActionBinding binding)) return default;

            WaxInteractAction executable = WaxInteractAction.None;
            string text;
            switch (binding.Target)
            {
                case WaxInteractTarget.TrayOrSpoon:
                    if (context.WorkStep == WaxWorkStep.LoadBeads)
                    {
                        if (context.CanLoadBead)
                        {
                            executable = binding.Action;
                            text = "E：ワックスを1粒入れる";
                        }
                        else
                        {
                            text = "投入できる在庫がありません（パネルで確認）";
                        }
                    }
                    else if (context.WorkStep == WaxWorkStep.Melt)
                    {
                        if (context.CanLoadBead)
                        {
                            executable = binding.Action;
                            text = "E：ワックスを1粒追加／炉への移動はパネルで調整（炉の上で自動加熱）";
                        }
                        else
                        {
                            text = "炉で溶かす（移動はパネルで調整・炉の上で自動加熱）";
                        }
                    }
                    else if (context.WorkStep == WaxWorkStep.Pour)
                    {
                        // 連続操作（スプーンの傾き・位置調整）は E 化せずパネル案内のみ。
                        text = "スプーンの傾き・位置はパネルで調整して注ぐ";
                    }
                    else
                    {
                        string stepLabel = WaxWorkFlow.Label(context.WorkStep);
                        if (context.CanLoadBead)
                        {
                            executable = binding.Action;
                            text = $"E：ワックスを1粒入れる（現在は「{stepLabel}」工程）";
                        }
                        else
                        {
                            text = $"現在は「{stepLabel}」工程（スプーン操作はパネルで調整）";
                        }
                    }
                    break;

                case WaxInteractTarget.WorkMat:
                    if (context.HasPouredWax && !context.IsHeadPressed)
                    {
                        executable = binding.Action;
                        text = context.WorkStep == WaxWorkStep.Press
                            ? "E：押す"
                            : "E：押す（注がれた蝋を押印）";
                    }
                    else if (context.IsHeadPressed)
                    {
                        text = context.CanReleaseHead || context.WorkStep == WaxWorkStep.Release
                            ? "ヘッドを見て E で外す"
                            : "冷えるまで待つ（ヘッドを下げたまま冷却）";
                    }
                    else
                    {
                        text = context.WorkStep == WaxWorkStep.Pour
                            ? "ここに蝋を注ぐ（スプーン操作はパネルで調整）"
                            : "注がれた蝋がありません（先に溶かして注ぐ）";
                    }
                    break;

                case WaxInteractTarget.StampHead:
                    if (context.IsHeadPressed && context.CanReleaseHead)
                    {
                        executable = binding.Action;
                        text = "E：ヘッドを外す";
                    }
                    else if (context.IsHeadPressed)
                    {
                        text = "冷却中（冷えて外せる状態になるまで待つ）";
                    }
                    else if (context.WorkStep == WaxWorkStep.Press && context.HasPouredWax)
                    {
                        text = "ヘッドの位置・傾きはパネルで調整／作業マットを見て E で押す";
                    }
                    else if (context.WorkStep == WaxWorkStep.Release)
                    {
                        text = "離型済み（パネルで完成品確定）";
                    }
                    else
                    {
                        text = "ヘッドの位置・傾きはパネルで調整";
                    }
                    break;

                case WaxInteractTarget.ResetStation:
                    if (context.CanReset)
                    {
                        executable = binding.Action;
                        text = "E：リセット";
                    }
                    else
                    {
                        text = "今はリセットできません（パネルで確認）";
                    }
                    break;

                case WaxInteractTarget.Furnace:
                    text = context.WorkStep == WaxWorkStep.Melt
                        ? "炉の切替・温度はパネルで調整（溶かす工程は自動加熱）"
                        : "炉の切替・温度はパネルで調整";
                    break;

                default:
                    return default;
            }

            return new WaxTargetPrompt(binding.Target, binding.DisplayName, text, executable);
        }

        internal static Vector2 ClampFirstPersonPosition(Vector2 position)
        {
            Vector2 clamped = ClampToRect(position, WalkableBounds);
            clamped = PushOutOfRect(clamped, WorkbenchCoreObstacle, WalkableBounds);
            clamped = PushOutOfRect(clamped, FurnaceObstacle, WalkableBounds);
            return ClampToRect(clamped, WalkableBounds);
        }

        internal static Vector2 StepFirstPerson(
            Vector2 current,
            float yawDegrees,
            float strafeInput,
            float forwardInput,
            float deltaSeconds)
        {
            if (!(deltaSeconds > 0f)) return ClampFirstPersonPosition(current);
            Vector2 input = new(strafeInput, forwardInput);
            float magnitude = input.magnitude;
            if (!(magnitude > 0f)) return ClampFirstPersonPosition(current);

            input /= magnitude;
            float yawRadians = yawDegrees * Mathf.Deg2Rad;
            float sinYaw = Mathf.Sin(yawRadians);
            float cosYaw = Mathf.Cos(yawRadians);
            Vector2 forward = new(sinYaw, cosYaw);
            Vector2 right = new(cosYaw, -sinYaw);
            Vector2 direction = right * input.x + forward * input.y;
            Vector2 next = current + direction * (WaxPlayerMovement.MoveSpeedMmPerSecond * deltaSeconds);
            return ClampFirstPersonPosition(next);
        }

        internal static Vector2 ClampFloorPosition(Vector2 position)
        {
            Rect walkable = WaxEnvironmentLayout.FloorWalkableBoundsXZ;
            Vector2 clamped = ClampToRect(position, walkable);
            clamped = PushOutOfRect(clamped, WaxEnvironmentLayout.DeskObstacleBoundsXZ, walkable);
            return ClampToRect(clamped, walkable);
        }

        internal static Vector2 StepFirstPersonFloor(
            Vector2 current,
            float yawDegrees,
            float strafeInput,
            float forwardInput,
            float deltaSeconds)
        {
            if (!(deltaSeconds > 0f)) return ClampFloorPosition(current);
            Vector2 input = new(strafeInput, forwardInput);
            float magnitude = input.magnitude;
            if (!(magnitude > 0f)) return ClampFloorPosition(current);

            input /= magnitude;
            float yawRadians = yawDegrees * Mathf.Deg2Rad;
            float sinYaw = Mathf.Sin(yawRadians);
            float cosYaw = Mathf.Cos(yawRadians);
            Vector2 forward = new(sinYaw, cosYaw);
            Vector2 right = new(cosYaw, -sinYaw);
            Vector2 direction = right * input.x + forward * input.y;
            Vector2 next = current + direction * (FirstPersonMoveSpeedMmPerSecond * deltaSeconds);
            return ClampFloorPosition(next);
        }

        internal static Vector3 EyeWorldPosition(Vector2 playerXZ)
            => new(playerXZ.x, WaxEnvironmentLayout.FloorY + WaxEnvironmentLayout.EyeHeightFromFloorMm, playerXZ.y);

        internal static (float yaw, float pitch) LookAtAngles(Vector3 eyePosition, Vector3 targetPosition)
        {
            Vector3 delta = targetPosition - eyePosition;
            float yaw = Mathf.Repeat(Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg, 360f);
            float horiz = Mathf.Sqrt(delta.x * delta.x + delta.z * delta.z);
            float pitch = Mathf.Clamp(
                -Mathf.Atan2(delta.y, Mathf.Max(1e-4f, horiz)) * Mathf.Rad2Deg,
                MinPitchDegrees,
                MaxPitchDegrees);
            return (yaw, pitch);
        }

        internal static Vector3 SeatedEyeWorldPosition(WaxLayoutSnapshot layout)
            => (layout ?? WaxLayoutSnapshot.Default).SeatedEyePosition;

        internal static Vector3 SeatedLookTarget(WaxLayoutSnapshot layout)
            => (layout ?? WaxLayoutSnapshot.Default).WorkMatCenter;

        internal static (float yaw, float pitch) SeatedDefaultLookAngles()
            => LookAtAngles(WaxEnvironmentLayout.SeatedEyeWorldPosition, WaxEnvironmentLayout.SeatedInitialLookTarget);

        internal static (float yaw, float pitch) SeatedDefaultLookAngles(WaxLayoutSnapshot layout)
            => LookAtAngles(SeatedEyeWorldPosition(layout), SeatedLookTarget(layout));

        internal static (float yaw, float pitch) ClampSeatedAngles(float yawDegrees, float pitchDegrees)
        {
            (float baseYaw, _) = SeatedDefaultLookAngles();
            return ClampSeatedAngles(yawDegrees, pitchDegrees, baseYaw);
        }

        internal static (float yaw, float pitch) ClampSeatedAngles(
            float yawDegrees, float pitchDegrees, float baseYawDegrees)
        {
            float clampedYawDelta = Mathf.Clamp(
                Mathf.DeltaAngle(baseYawDegrees, yawDegrees),
                -SeatedYawPanHalfRangeDegrees,
                SeatedYawPanHalfRangeDegrees);
            float clampedYaw = Mathf.Repeat(baseYawDegrees + clampedYawDelta, 360f);
            float clampedPitch = Mathf.Clamp(pitchDegrees, SeatedMinPitchDegrees, SeatedMaxPitchDegrees);
            return (clampedYaw, clampedPitch);
        }

        internal static (float yaw, float pitch) StepSeatedLook(
            float currentYawDegrees,
            float currentPitchDegrees,
            float mouseDeltaX,
            float mouseDeltaY)
        {
            (float baseYaw, _) = SeatedDefaultLookAngles();
            return StepSeatedLook(currentYawDegrees, currentPitchDegrees, mouseDeltaX, mouseDeltaY, baseYaw);
        }

        internal static (float yaw, float pitch) StepSeatedLook(
            float currentYawDegrees,
            float currentPitchDegrees,
            float mouseDeltaX,
            float mouseDeltaY,
            float baseYawDegrees)
        {
            float currentDelta = Mathf.DeltaAngle(baseYawDegrees, currentYawDegrees);
            float nextDelta = Mathf.Clamp(
                currentDelta + mouseDeltaX * MouseSensitivityDegreesPerPixel,
                -SeatedYawPanHalfRangeDegrees,
                SeatedYawPanHalfRangeDegrees);
            float nextYaw = Mathf.Repeat(baseYawDegrees + nextDelta, 360f);
            float nextPitch = currentPitchDegrees - mouseDeltaY * MouseSensitivityDegreesPerPixel;
            return ClampSeatedAngles(nextYaw, nextPitch, baseYawDegrees);
        }

        internal static (float yaw, float pitch) ApplySeatedPlayerLookInput(
            float currentYawDegrees,
            float currentPitchDegrees,
            float mouseDeltaX,
            float mouseDeltaY)
        {
            (float baseYaw, _) = SeatedDefaultLookAngles();
            return ApplySeatedPlayerLookInput(currentYawDegrees, currentPitchDegrees, mouseDeltaX, mouseDeltaY, baseYaw);
        }

        internal static (float yaw, float pitch) ApplySeatedPlayerLookInput(
            float currentYawDegrees,
            float currentPitchDegrees,
            float mouseDeltaX,
            float mouseDeltaY,
            float baseYawDegrees)
        {
            if (!SeatedPlayerLookEnabled)
                return (currentYawDegrees, currentPitchDegrees);
            return StepSeatedLook(currentYawDegrees, currentPitchDegrees, mouseDeltaX, mouseDeltaY, baseYawDegrees);
        }

        internal static WaxInteractTarget RaycastTarget(
            Ray ray,
            IReadOnlyList<WaxInteractTargetVolume> volumes,
            float maxDistance = InteractionReachMm)
        {
            if (volumes == null || !(maxDistance > 0f)) return WaxInteractTarget.None;

            WaxInteractTarget bestTarget = WaxInteractTarget.None;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < volumes.Count; i++)
            {
                WaxInteractTargetVolume volume = volumes[i];
                if (volume.Target == WaxInteractTarget.None) continue;
                if (!volume.WorldBounds.IntersectRay(ray, out float distance)) continue;
                if (distance < 0f || distance > maxDistance || distance >= bestDistance) continue;
                bestDistance = distance;
                bestTarget = volume.Target;
            }
            return bestTarget;
        }

        internal static bool IsStrictlyInside(Vector2 position, Rect rect)
            => position.x > rect.xMin && position.x < rect.xMax
                && position.y > rect.yMin && position.y < rect.yMax;

        private static Vector2 ClampToRect(Vector2 position, Rect rect)
            => new(
                Mathf.Clamp(position.x, rect.xMin, rect.xMax),
                Mathf.Clamp(position.y, rect.yMin, rect.yMax));

        private static bool IsInsideInclusive(Vector2 position, Rect rect)
            => position.x >= rect.xMin && position.x <= rect.xMax
                && position.y >= rect.yMin && position.y <= rect.yMax;

        private static Vector2 PushOutOfRect(Vector2 position, Rect obstacle, Rect walkable)
        {
            if (!IsStrictlyInside(position, obstacle)) return position;

            Vector2[] candidates =
            {
                new(obstacle.xMin, position.y),
                new(obstacle.xMax, position.y),
                new(position.x, obstacle.yMin),
                new(position.x, obstacle.yMax),
            };

            bool foundWalkable = false;
            float bestWalkableDist = float.PositiveInfinity;
            Vector2 bestWalkable = position;

            float bestAnyDist = float.PositiveInfinity;
            Vector2 bestAny = position;

            for (int i = 0; i < candidates.Length; i++)
            {
                Vector2 candidate = candidates[i];
                float dist = (candidate - position).sqrMagnitude;
                if (dist < bestAnyDist)
                {
                    bestAnyDist = dist;
                    bestAny = candidate;
                }
                if (IsInsideInclusive(candidate, walkable) && dist < bestWalkableDist)
                {
                    foundWalkable = true;
                    bestWalkableDist = dist;
                    bestWalkable = candidate;
                }
            }
            return foundWalkable ? bestWalkable : bestAny;
        }
    }
}
