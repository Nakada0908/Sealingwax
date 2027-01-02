using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxStepCameraStopId
    {
        Home = 0,
        LoadBeads = 1,
        Melt = 2,
        Pour = 3,
        Press = 4,
        Cool = 5,
        Release = 6,
        Blending = 7,
    }

    [Serializable]
    internal struct WaxStepCameraStopParams
    {
        [SerializeField, Min(0f), Tooltip("対応ステーション中心からの水平手前距離（mm）")]
        private float distanceMm;

        [SerializeField, Min(0f), Tooltip("対応ステーション中心からのカメラ高さ（mm）")]
        private float heightMm;

        [SerializeField, Range(0f, 80f), Tooltip("基準の見下ろし角（度）")]
        private float lookDownDegrees;

        internal float DistanceMm => Mathf.Max(0f, distanceMm);
        internal float HeightMm => Mathf.Max(0f, heightMm);
        internal float LookDownDegrees => Mathf.Clamp(
            lookDownDegrees,
            WaxFirstPersonInteractions.SeatedMinPitchDegrees,
            WaxFirstPersonInteractions.SeatedMaxPitchDegrees);

        internal WaxStepCameraStopParams(float distanceMm, float heightMm, float lookDownDegrees)
        {
            this.distanceMm = distanceMm;
            this.heightMm = heightMm;
            this.lookDownDegrees = lookDownDegrees;
        }
    }

    internal readonly struct WaxStepCameraConfig
    {
        internal readonly float TransitionSeconds;
        internal readonly WaxStepCameraStopParams LoadBeads;
        internal readonly WaxStepCameraStopParams Melt;
        internal readonly WaxStepCameraStopParams Pour;
        internal readonly WaxStepCameraStopParams Press;
        internal readonly WaxStepCameraStopParams Cool;
        internal readonly WaxStepCameraStopParams Release;
        internal readonly WaxStepCameraStopParams Blending;

        internal WaxStepCameraConfig(
            float transitionSeconds,
            WaxStepCameraStopParams loadBeads,
            WaxStepCameraStopParams melt,
            WaxStepCameraStopParams pour,
            WaxStepCameraStopParams press,
            WaxStepCameraStopParams cool,
            WaxStepCameraStopParams release,
            WaxStepCameraStopParams blending)
        {
            TransitionSeconds = Mathf.Max(0f, transitionSeconds);
            LoadBeads = loadBeads;
            Melt = melt;
            Pour = pour;
            Press = press;
            Cool = cool;
            Release = release;
            Blending = blending;
        }

        internal static WaxStepCameraConfig Default => new(
            WaxStepCameras.DefaultTransitionSeconds,
            WaxStepCameras.DefaultLoadBeadsStop,
            WaxStepCameras.DefaultMeltStop,
            WaxStepCameras.DefaultPourStop,
            WaxStepCameras.DefaultPressStop,
            WaxStepCameras.DefaultCoolStop,
            WaxStepCameras.DefaultReleaseStop,
            WaxStepCameras.DefaultBlendingStop);

        internal WaxStepCameraStopParams ParamsFor(WaxStepCameraStopId stopId) => stopId switch
        {
            WaxStepCameraStopId.LoadBeads => LoadBeads,
            WaxStepCameraStopId.Melt => Melt,
            WaxStepCameraStopId.Pour => Pour,
            WaxStepCameraStopId.Press => Press,
            WaxStepCameraStopId.Cool => Cool,
            WaxStepCameraStopId.Release => Release,
            WaxStepCameraStopId.Blending => Blending,
            _ => throw new ArgumentOutOfRangeException(nameof(stopId), stopId, "ストップ計算パラメータが存在しないストップIDです。"),
        };
    }

    internal readonly struct WaxStepCameraPose
    {
        internal readonly Vector3 Position;
        internal readonly float YawDegrees;
        internal readonly float PitchDegrees;

        internal Quaternion Rotation => Quaternion.Euler(PitchDegrees, YawDegrees, 0f);

        internal WaxStepCameraPose(Vector3 position, float yawDegrees, float pitchDegrees)
        {
            Position = position;
            YawDegrees = yawDegrees;
            PitchDegrees = pitchDegrees;
        }
    }

    internal readonly struct WaxStepCameraStop
    {
        internal readonly WaxStepCameraStopId Id;
        internal readonly Vector3 Position;
        internal readonly Vector3 LookTarget;
        internal readonly float BaseYawDegrees;
        internal readonly float BasePitchDegrees;

        internal WaxStepCameraPose Pose => new(Position, BaseYawDegrees, BasePitchDegrees);

        internal WaxStepCameraStop(
            WaxStepCameraStopId id,
            Vector3 position,
            Vector3 lookTarget,
            float baseYawDegrees,
            float basePitchDegrees)
        {
            Id = id;
            Position = position;
            LookTarget = lookTarget;
            BaseYawDegrees = baseYawDegrees;
            BasePitchDegrees = basePitchDegrees;
        }
    }

    // 項目337：作業ステップ連動カメラのストップ計算・対応表・smoothstep 補間。
    internal static class WaxStepCameras
    {
        internal const float DefaultTransitionSeconds = 0.8f;

        internal static readonly WaxStepCameraStopParams DefaultLoadBeadsStop = new(130f, 55f, 20f);
        internal static readonly WaxStepCameraStopParams DefaultMeltStop = new(110f, 45f, 18f);
        // 項目383：炉上で加熱中のスプーンを斜め上から覗く近接視点。
        // スプーン半径18mm・リム深さ8.1mm（中心からの縁越え仰角24.2°、手前側約34.1°）に対し、
        // atan2(54, 42)≈52.1° で内面全体を見渡し、直線距離約68.4mm（FOV58°で画面縦幅約75.8mm）で内径36mmを大きく映す。
        internal static readonly WaxStepCameraStopParams DefaultMeltHeatingCloseupStop = new(42f, 54f, 52f);
        internal static readonly WaxStepCameraStopParams DefaultPourStop = new(95f, 70f, 32f);
        internal static readonly WaxStepCameraStopParams DefaultPressStop = new(85f, 40f, 20f);
        internal static readonly WaxStepCameraStopParams DefaultCoolStop = new(120f, 55f, 22f);
        internal static readonly WaxStepCameraStopParams DefaultReleaseStop = new(95f, 35f, 16f);
        internal static readonly WaxStepCameraStopParams DefaultBlendingStop = new(110f, 50f, 20f);

        internal static readonly (WaxWorkStep step, WaxStepCameraStopId stop)[] StepStopTable =
        {
            (WaxWorkStep.LoadBeads, WaxStepCameraStopId.LoadBeads),
            (WaxWorkStep.Melt, WaxStepCameraStopId.Melt),
            (WaxWorkStep.Pour, WaxStepCameraStopId.Pour),
            (WaxWorkStep.Press, WaxStepCameraStopId.Press),
            (WaxWorkStep.Cool, WaxStepCameraStopId.Cool),
            (WaxWorkStep.Release, WaxStepCameraStopId.Release),
        };

        internal static bool TryGetStopForStep(WaxWorkStep step, out WaxStepCameraStopId stopId)
        {
            for (int i = 0; i < StepStopTable.Length; i++)
            {
                if (StepStopTable[i].step == step)
                {
                    stopId = StepStopTable[i].stop;
                    return true;
                }
            }

            stopId = default;
            return false;
        }

        internal static WaxStepCameraStopId StopForStep(WaxWorkStep step)
            => TryGetStopForStep(step, out WaxStepCameraStopId stopId)
                ? stopId
                : throw new ArgumentOutOfRangeException(nameof(step), step, "未定義の作業ステップです。");

        internal static Vector3 StationCenter(WaxLayoutSnapshot layout, WaxStepCameraStopId stopId)
        {
            WaxLayoutSnapshot resolved = layout ?? WaxLayoutSnapshot.Default;
            return stopId switch
            {
                WaxStepCameraStopId.Home => WaxFirstPersonInteractions.SeatedLookTarget(resolved),
                WaxStepCameraStopId.LoadBeads => (resolved.WaxTrayPosition + resolved.FurnacePosition) * 0.5f,
                WaxStepCameraStopId.Melt => resolved.FurnacePosition,
                WaxStepCameraStopId.Pour => resolved.WorkMatCenter,
                WaxStepCameraStopId.Press => resolved.WorkMatCenter,
                WaxStepCameraStopId.Cool => resolved.WorkMatCenter,
                WaxStepCameraStopId.Release => resolved.WorkMatCenter,
                WaxStepCameraStopId.Blending => resolved.FurnacePosition,
                _ => throw new ArgumentOutOfRangeException(nameof(stopId), stopId, "未知のカメラストップIDです。"),
            };
        }

        internal static Vector3 DefaultHeatingSpoonBowlCenter(WaxLayoutSnapshot layout)
        {
            WaxLayoutSnapshot resolved = layout ?? WaxLayoutSnapshot.Default;
            return resolved.FurnacePosition
                + Vector3.up * WaxFurnaceModelCatalog.EffectiveSupportHeightMm(WaxFurnaceModelCatalog.Default);
        }

        internal static WaxStepCameraStop ComputeMeltHeatingCloseupStop(
            Vector3 spoonBowlCenter,
            WaxStepCameraStopParams parameters)
        {
            Vector3 position = new(
                spoonBowlCenter.x,
                spoonBowlCenter.y + parameters.HeightMm,
                spoonBowlCenter.z - parameters.DistanceMm);
            (float yaw, _) = WaxFirstPersonInteractions.LookAtAngles(position, spoonBowlCenter);
            float pitch = parameters.LookDownDegrees;
            return new WaxStepCameraStop(WaxStepCameraStopId.Melt, position, spoonBowlCenter, yaw, pitch);
        }

        internal static WaxStepCameraStop ComputeMeltHeatingCloseupStop(
            WaxLayoutSnapshot layout,
            WaxStepCameraStopParams parameters)
            => ComputeMeltHeatingCloseupStop(DefaultHeatingSpoonBowlCenter(layout), parameters);

        internal static WaxStepCameraStop ComputeMeltHeatingCloseupStop(WaxLayoutSnapshot layout)
            => ComputeMeltHeatingCloseupStop(layout, DefaultMeltHeatingCloseupStop);

        internal static WaxStepCameraStop ComputeStop(WaxLayoutSnapshot layout, WaxStepCameraStopId stopId)
            => ComputeStop(layout, stopId, WaxStepCameraConfig.Default);

        internal static WaxStepCameraStop ComputeStop(
            WaxLayoutSnapshot layout,
            WaxStepCameraStopId stopId,
            WaxStepCameraConfig config)
        {
            WaxLayoutSnapshot resolved = layout ?? WaxLayoutSnapshot.Default;
            if (stopId == WaxStepCameraStopId.Home)
            {
                Vector3 homePosition = WaxFirstPersonInteractions.SeatedEyeWorldPosition(resolved);
                Vector3 homeTarget = WaxFirstPersonInteractions.SeatedLookTarget(resolved);
                (float homeYaw, float homePitch) = WaxFirstPersonInteractions.LookAtAngles(homePosition, homeTarget);
                return new WaxStepCameraStop(stopId, homePosition, homeTarget, homeYaw, homePitch);
            }

            Vector3 target = StationCenter(resolved, stopId);
            WaxStepCameraStopParams parameters = config.ParamsFor(stopId);
            Vector3 position = new(target.x, target.y + parameters.HeightMm, target.z - parameters.DistanceMm);
            (float yaw, _) = WaxFirstPersonInteractions.LookAtAngles(position, target);
            float pitch = parameters.LookDownDegrees;
            return new WaxStepCameraStop(stopId, position, target, yaw, pitch);
        }

        internal static float SmoothStep01(float t)
        {
            float x = Mathf.Clamp01(t);
            return x * x * (3f - 2f * x);
        }

        internal static WaxStepCameraPose InterpolatePose(WaxStepCameraPose start, WaxStepCameraPose end, float t)
        {
            float s = SmoothStep01(t);
            if (s <= 0f) return start;
            if (s >= 1f) return end;

            Vector3 position = Vector3.LerpUnclamped(start.Position, end.Position, s);
            float yaw = Mathf.Repeat(start.YawDegrees + Mathf.DeltaAngle(start.YawDegrees, end.YawDegrees) * s, 360f);
            float pitch = Mathf.LerpUnclamped(start.PitchDegrees, end.PitchDegrees, s);
            return new WaxStepCameraPose(position, yaw, pitch);
        }
    }

    internal sealed class WaxStepCameraController
    {
        private WaxStepCameraPose startPose;
        private WaxStepCameraStop targetStopSnapshot;
        private float elapsed;
        private float duration;

        internal bool Enabled { get; private set; }
        internal WaxStepCameraStopId CurrentStop { get; private set; } = WaxStepCameraStopId.Home;
        internal WaxStepCameraStopId TargetStop { get; private set; } = WaxStepCameraStopId.Home;
        internal WaxStepCameraStop TargetStopSnapshot => targetStopSnapshot;
        internal WaxStepCameraPose CurrentPose { get; private set; }
        internal float ActiveBaseYawDegrees { get; private set; }
        internal float ActiveBasePitchDegrees { get; private set; }
        internal bool IsTransitioning { get; private set; }
        internal bool IsInputBlocked => Enabled && IsTransitioning;

        internal void SetEnabled(bool enabled)
        {
            Enabled = enabled;
            if (!enabled)
            {
                IsTransitioning = false;
            }
        }

        internal void SnapTo(WaxStepCameraStop stop)
        {
            targetStopSnapshot = stop;
            startPose = stop.Pose;
            elapsed = 0f;
            duration = 0f;
            IsTransitioning = false;
            CurrentStop = stop.Id;
            TargetStop = stop.Id;
            CurrentPose = stop.Pose;
            ActiveBaseYawDegrees = stop.BaseYawDegrees;
            ActiveBasePitchDegrees = stop.BasePitchDegrees;
        }

        internal void BeginTransition(WaxStepCameraPose fromPose, WaxStepCameraStop targetStop, float durationSeconds)
        {
            if (!Enabled) return;
            if (durationSeconds <= 0f)
            {
                SnapTo(targetStop);
                return;
            }

            startPose = fromPose;
            targetStopSnapshot = targetStop;
            elapsed = 0f;
            duration = durationSeconds;
            IsTransitioning = true;
            TargetStop = targetStop.Id;
            CurrentPose = fromPose;
            ActiveBaseYawDegrees = targetStop.BaseYawDegrees;
            ActiveBasePitchDegrees = targetStop.BasePitchDegrees;
        }

        internal bool Advance(float deltaSeconds)
        {
            if (!Enabled || !IsTransitioning) return false;
            if (deltaSeconds > 0f) elapsed += deltaSeconds;

            float t = duration > 0f ? elapsed / duration : 1f;
            if (t >= 1f)
            {
                SnapTo(targetStopSnapshot);
                return true;
            }

            CurrentPose = WaxStepCameras.InterpolatePose(startPose, targetStopSnapshot.Pose, t);
            return true;
        }
    }
}
