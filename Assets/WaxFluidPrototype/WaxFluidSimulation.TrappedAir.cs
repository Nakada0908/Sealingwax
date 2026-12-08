using System;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed partial class WaxFluidSimulation
    {
        internal readonly WaxTrappedAir TrappedAir = new();
        internal bool ClosedGrooveEnds { get; private set; }
        internal bool IsTrappedAirTrial { get; private set; }
        private Vector4[] airPositionReadback;

        internal void SetClosedGrooveEnds(bool closed)
        {
            ClosedGrooveEnds = closed;
            TrappedAir.Reset();
        }

        // 計測専用の同期読み戻し。GUIは仮の0.2秒間隔と押し切り時だけ呼ぶ。
        internal void MeasureTrappedAir(bool stampActive, float height, float tilt, float offset = 0f)
        {
            if (!stampActive || spoonActive || Count == 0)
            {
                TrappedAir.Reset();
                return;
            }
            if (airPositionReadback == null) airPositionReadback = new Vector4[Capacity];
            Positions.GetData(airPositionReadback, 0, 0, Count);
            TrappedAir.Sample(airPositionReadback, Count, GrooveWidth, ClosedGrooveEnds, height, tilt, offset);
        }

        internal void ResetTrappedAirTrial(bool closed)
        {
            ResetMelting();
            SetClosedGrooveEnds(closed);
            SetGrooveWidth(DefaultGrooveWidth);
            // 仮: 封止と押し込みだけを比較する制御配置。15×25×4層＝1,500粒子＝1.5g。
            // 蝋を落とす待ち時間で冷やさず、溝全長を覆った状態から既存PBFで押す。
            var points = new Vector4[WaxBeadMelting.MaximumParticles];
            var colors = new int[points.Length];
            int i = 0;
            for (int y = 0; y < 4; y++)
            for (int z = -12; z <= 12; z++)
            for (int x = -7; x <= 7; x++)
            {
                points[i] = new Vector4(x * Spacing, ParticleRadius + y * Spacing, z * Spacing, 1f);
                colors[i] = i < WaxBeadMelting.ParticlesPerBead * 2 ? WaxParticleColor.Units : 0;
                i++;
            }
            if (!TryAppendParticles(points, points.Length, colors, WaxThermalModel.InitialWaxTemperature) || !CapturePouredWax())
                throw new InvalidOperationException("閉じ込め空気の比較試験を準備できません。");
            IsTrappedAirTrial = true;
            Reset();
        }
    }
}
