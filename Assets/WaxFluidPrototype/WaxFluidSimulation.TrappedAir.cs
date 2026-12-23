using System;
using Unity.Profiling;
using UnityEngine;
using UnityEngine.Rendering;

namespace Sealingwax.Prototype
{
    internal sealed partial class WaxFluidSimulation
    {
        private static readonly ProfilerMarker AirReadbackWait = new("Wax fluid: sync readback (groove air)");

        internal const float DefaultTrappedAirPressureStrength = 0.35f;
        internal readonly WaxTrappedAir TrappedAir;
        internal bool ClosedGrooveEnds { get; private set; }
        internal bool IsTrappedAirTrial { get; private set; }
        internal float TrappedAirPressureStrength { get; private set; } = DefaultTrappedAirPressureStrength;
        private readonly Vector4[] trappedAirSections = new Vector4[WaxTrappedAir.Sections];
        private Vector4[] airPositionReadback;
        private AsyncGPUReadbackRequest airReadback;
        private bool airReadbackPending;
        private int airReadbackVersion;
        private (int count, float height, float tilt, float offset) airReadbackSample;

        internal void SetClosedGrooveEnds(bool closed)
        {
            ClosedGrooveEnds = closed && !UsesPatternStamp;
            airReadbackVersion = -1;
            TrappedAir.Reset();
        }

        internal void SetTrappedAirPressureStrength(float strength)
            => TrappedAirPressureStrength = Mathf.Clamp01(strength);

        private void SetTrappedAirPressureForStep(bool pressing)
        {
            float strength = pressing && ClosedGrooveEnds && TrappedAir.AirVolume > 0f
                ? TrappedAirPressureStrength : 0f;
            solver.SetFloat(ShaderId.TrappedAirStrength, strength);
            if (strength <= 0f) return;

            // 旧方式は同じPBFで押し、深さ2層・半分に仮圧縮した小さな空気領域のうち、
            // 粒子と重なるセルだけを有効充填率から引く。1.5gの実測は開放約90%／閉塞88.4%（差約1.6ポイント）。
            // 採取済みの体積を天井1層分で正規化し、ヘッド局所の長手方向の圧力分布にする。
            float sectionLayerVolume = TrappedAir.TotalVolume / (WaxTrappedAir.Sections * WaxTrappedAir.DepthSamples);
            for (int i = 0; i < trappedAirSections.Length; i++)
                trappedAirSections[i].x = Mathf.Clamp01(TrappedAir.SectionAir(i) / sectionLayerVolume);
            solver.SetVectorArray(ShaderId.TrappedAirSections, trappedAirSections);

            // 粒子中心が空気層の下面に届く手前から、1粒子間隔かけて圧力を立ち上げる。
            float airHalfLayer = 0.5f * GrooveDepth / WaxTrappedAir.DepthSamples;
            solver.SetFloat(ShaderId.TrappedAirPressureStart,
                TrappedAir.AirLocalCenter.y - airHalfLayer - TrappedAir.CoverageRadius - ParticleSpacing);
        }

        // 比較試験・閉塞・押し切り時など、測定の瞬間を固定する同期読み戻し。
        internal void MeasureTrappedAir(bool stampActive, float height, float tilt, float offset = 0f)
        {
            airReadbackVersion = -1;
            if (!stampActive || UsesPatternStamp || spoonActive || Count == 0)
            {
                TrappedAir.Reset();
                return;
            }
            if (airPositionReadback == null) airPositionReadback = new Vector4[Capacity];
            // Both measurement paths sample a read-only view of the CPU snapshot of Positions.
            using (AirReadbackWait.Auto()) Positions.GetData(airPositionReadback, 0, 0, Count);
            TrappedAir.Sample(airPositionReadback.AsSpan(0, Count), GrooveWidth, ClosedGrooveEnds, height, tilt, offset);
        }

        internal bool UpdateOpenAirMeasurement(bool stampActive, bool sampleDue, float height, float tilt, float offset)
        {
            if (airReadbackPending && airReadback.done)
            {
                airReadbackPending = false;
                if (stampActive && airReadbackVersion == stateVersion)
                {
                    if (airReadback.hasError)
                    {
                        MeasureTrappedAir(true, height, tilt, offset);
                        return true;
                    }
                    var pose = airReadbackSample;
                    CopyParticleVectors(airReadback, airPositionReadback, pose.count);
                    TrappedAir.Sample(airPositionReadback.AsSpan(0, pose.count), GrooveWidth, false,
                        pose.height, pose.tilt, pose.offset);
                }
            }

            if (!sampleDue || airReadbackPending) return false;
            if (!stampActive || UsesPatternStamp || spoonActive || Count == 0)
            {
                TrappedAir.Reset();
                return true;
            }

            // 通常の開放試験の途中計測では、GPUを待たず、採取時のヘッド姿勢と組み合わせる。
            airPositionReadback ??= new Vector4[Capacity];
            airReadbackSample = (Count, height, tilt, offset);
            airReadbackVersion = stateVersion;
            airReadback = RequestParticleVectors(Positions, airReadbackSample.count);
            airReadbackPending = true;
            return true;
        }

#if UNITY_EDITOR
        internal void ResetTrappedAirTrial(bool closed)
        {
            SetPatternStamp(false);
            ResetMelting();
            SetClosedGrooveEnds(closed);
            SetGrooveWidth(DefaultGrooveWidth);
            // 仮: 封止と押し込みだけを比較する制御配置。6層で5,000粒子＝1.5g。
            // 蝋を落とす待ち時間で冷やさず、溝全長を覆った状態から既存PBFで押す。
            var points = new Vector4[BatchParticleCount];
            var colors = new Vector3Int[points.Length];
            int i = 0;
            float scale = Spacing / ParticleSpacing;
            int layers = FineParticles ? Mathf.Max(1, Mathf.RoundToInt(6f * scale)) : 6;
            int length = FineParticles ? Mathf.Max(1, Mathf.RoundToInt(40f * scale)) : 40;
            int width = FineParticles ? Mathf.Max(1, Mathf.CeilToInt(BatchParticleCount / (float)(layers * length))) : 21;
            for (int y = 0; y < layers; y++)
            for (int z = 0; z < length; z++)
            for (int x = 0; x < width && i < points.Length; x++)
            {
                // Omit only the outermost positions in the top layer to keep the groove covered.
                if (!FineParticles && y == 5 && (z == 0 || z == 39) && x != 10) continue;
                points[i] = new Vector4((x - (width - 1) * 0.5f) * ParticleSpacing, CollisionRadius + y * ParticleSpacing, (z - (length - 1) * 0.5f) * ParticleSpacing, 1f);
                colors[i] = i < PortionsPerBead * 2 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
                i++;
            }
            if (!TryAppendParticles(points, points.Length, colors, WaxThermalModel.InitialWaxTemperature) || !CapturePouredWax())
                throw new InvalidOperationException("閉じ込め空気の比較試験を準備できません。");
            IsPresetWax = true;
            IsTrappedAirTrial = true;
            Reset();
        }
#endif
    }
}
