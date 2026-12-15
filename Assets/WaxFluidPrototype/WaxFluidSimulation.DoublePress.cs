using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal sealed partial class WaxFluidSimulation
    {
        // 仮: 裏打ちの隙間は粒子1層分。背景は元の質量と直径を目安に重ねて落とす。
        internal const float BackingGap = Spacing;
        private const int BackgroundLayers = 5;
        private const int BackgroundGridRadius = 15;
        private const int BackgroundParticles = 3169; // 0.9507 g（元は0.951 g）。
        private const float BackgroundTemperature = 95f; // 仮: 押し切るまで流れるように高めに注ぐ。
        internal int MountedPartCount { get; private set; }
        internal int BackgroundCount { get; private set; }
        internal WaxCutResult DoublePressSource { get; private set; }
        internal WaxColorTotals OffcutColorUnits { get; private set; }
        internal int OffcutCount => DoublePressSource == null ? 0 : DoublePressSource.Positions.Length - DoublePressSource.PartCount;
        private float mountedHeight;
        private ComputeBuffer backgroundPourXZ;

        internal bool TryMountPart(WaxCutResult cut, float raisedHeight, float secondPressHeight)
        {
            if (UsesPatternStamp || spoonActive || cut == null || cut.PartCount == 0 || DoublePressSource != null) return false;

            // 端材は切り出し時の記録に残す。作業中のバッファにはヘッドへ移す部分だけ入れる。
            var positions = new Vector4[cut.PartCount];
            var colors = new Vector3Int[cut.PartCount];
            var glitter = cut.GlitterUnits != null ? new Vector3Int[cut.PartCount] : null;
            var thermal = new Vector4[cut.PartCount];
            var oldToNew = new int[cut.Positions.Length];
            Array.Fill(oldToNew, -1);
            float lift = raisedHeight - secondPressHeight + ParticleSpacing;
            int count = 0;
            long offcutR = 0L, offcutG = 0L, offcutB = 0L;
            for (int i = 0; i < cut.Positions.Length; i++)
            {
                if (!cut.InPart[i])
                {
                    Vector3Int c = cut.ColorUnits[i];
                    offcutR += c.x;
                    offcutG += c.y;
                    offcutB += c.z;
                    continue;
                }
                oldToNew[i] = count;
                Vector4 position = cut.Positions[i];
                position.y += lift;
                position.w = 1f;
                positions[count] = position;
                colors[count] = cut.ColorUnits[i];
                if (glitter != null) glitter[count] = cut.GlitterUnits[i];
                thermal[count++] = cut.ThermalState[i];
            }
            OffcutColorUnits += new WaxColorTotals(offcutR, offcutG, offcutB);

            var bubbles = new WaxBubble[BubbleCapacity];
            for (int i = 0; i < bubbles.Length; i++)
            {
                WaxBubble bubble = cut.Bubbles[i];
                if (!cut.ContainsBubble(bubble)) continue;
                bubble.OffsetHost.w = oldToNew[bubble.Host];
                bubble.PositionRadius.y += lift;
                bubbles[i] = bubble;
            }

            ResetPourCount();
            SetReheating(0);
            DoublePressSource = cut;
            MountedPartCount = count;
            mountedHeight = raisedHeight;
            SetActiveCount(count);
            Positions.SetData(positions);
            velocities.SetData(zeroVelocities, 0, 0, count);
            SetInitialColors(colors, trackUniformity: false);
            SetInitialGlitter(glitter);
            ThermalState.SetData(thermal);
            ReadThermalSummary();
            ResetBubbles(bubbles);
            return true;
        }

        internal bool TryPourBackground(float centerX)
        {
            if (MountedPartCount == 0 || BackgroundCount != 0) return false;

            // 現在の平均色からパレット内で RGB 距離が最大の色を下地に選ぶ（同点はパレット順の先頭）。
            Color meanColor = ExpectedColorUnits.MeanColor(MountedPartCount);
            Vector3Int color = WaxParticleColor.PaletteUnits(WaxParticleColor.FarthestPaletteIndex(meanColor));
            var positions = new List<Vector4>();
            if (FineParticles)
            {
                // Keep the original full-layer radius and fill exactly the scaled mass.
                const float radiusMm = BackgroundGridRadius * Spacing;
                int extent = Mathf.CeilToInt(radiusMm / ParticleSpacing);
                var layerPoints = new List<Vector2>();
                for (int z = -extent; z <= extent; z++)
                for (int x = -extent; x <= extent; x++)
                {
                    Vector2 point = new Vector2(x, z) * ParticleSpacing;
                    if (point.sqrMagnitude <= radiusMm * radiusMm) layerPoints.Add(point);
                }
                layerPoints.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));
                int targetCount = ScaleParticleCount(BackgroundParticles);
                for (int i = 0; i < targetCount; i++)
                {
                    Vector2 point = layerPoints[i % layerPoints.Count];
                    positions.Add(new Vector4(centerX + point.x,
                        CollisionRadius + 2f * PreviousSpacing + i / layerPoints.Count * ParticleSpacing, point.y, 1f));
                }
            }
            else
            {
                for (int layer = 0; layer < BackgroundLayers; layer++)
                {
                    bool top = layer + 1 == BackgroundLayers;
                    int radius = top ? 11 : BackgroundGridRadius;
                    int radiusSquared = top ? 104 : radius * radius;
                    for (int z = -radius; z <= radius; z++)
                    for (int x = -radius; x <= radius; x++)
                    {
                        if (x * x + z * z > radiusSquared) continue;
                        // 台からの落下距離を維持する。最上層は中央に寄せる。
                        positions.Add(new Vector4(centerX + x * Spacing,
                            ParticleRadius + 2f * PreviousSpacing + layer * Spacing, z * Spacing, 1f));
                    }
                }
            }

            int count = positions.Count;
            if (Count + count > Capacity) return false;
            var pourXZ = new Vector2[count];
            for (int i = 0; i < count; i++) pourXZ[i] = new Vector2(positions[i].x, positions[i].z);
            backgroundPourXZ.SetData(pourXZ);
            var colors = new Vector3Int[count];
            Array.Fill(colors, color);
            Positions.SetData(positions, 0, Count, count);
            velocities.SetData(zeroVelocities, 0, Count, count);
            ColorUnits.SetData(colors, 0, Count, count);
            GlitterUnits.SetData(zeroGlitter, 0, Count, count);
            float temperature = Mathf.Min(BackgroundTemperature, TemperatureLimit);
            Array.Fill(thermalEmission, new Vector4(temperature, 1f, 0f, 0f), 0, count);
            ThermalState.SetData(thermalEmission, 0, Count, count);
            ExpectedColorUnits += WaxColorTotals.FromUnits(color, count);
            if (colorIsUniform)
            {
                if (!uniformColor.HasValue) uniformColor = color;
                else if (uniformColor.Value != color)
                {
                    colorIsUniform = false;
                    uniformColor = null;
                }
            }
            BackgroundCount = count;
            SetActiveCount(Count + count);
            stateVersion++;
            ReadThermalSummary();
            return true;
        }

        internal bool TryDetachMountedPart()
        {
            if (MountedPartCount == 0 || BackgroundCount == 0) return false;
            ReadThermalSummary();
            if (!CanReleaseHead) return false;
            // 離型後も同じ粒子列に残し、全体を既存の固化蝋と同じように世界座標へ固定する。
            MountedPartCount = 0;
            return true;
        }

        private void ResetDoublePress()
        {
            MountedPartCount = BackgroundCount = 0;
            OffcutColorUnits = WaxColorTotals.Zero;
            DoublePressSource = null;
        }
    }
}
