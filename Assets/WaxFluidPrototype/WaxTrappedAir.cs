using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 06-1: CPUの溝内サンプル。欠けを充填表示へ反映する方式で、流体バッファは変更しない。
    internal sealed class WaxTrappedAir
    {
        // 仮: 格子の目安は既存の粒子間隔、深さは2層、長手方向の表示は5区画。
        internal const int DepthSamples = 2;
        internal const int Sections = 5;
        // 仮: 蝋の連続した表面を粒子間隔の0.91倍の球で近似（衝突半径とは別）。
        internal const float WaxCoverageRadius = WaxFluidSimulation.Spacing * 0.91f;
        // 仮: 閉鎖時の空気は体積の半分まで圧縮され、天井側に残る。圧力計算は行わない。
        internal const float RemainingAirFraction = 0.5f;

        private readonly float spacing;
        internal float CoverageRadius { get; }
        private float CoverageZOrigin => -WaxFluidSimulation.StampRadius - CoverageRadius;
        private readonly int[] coverageHeads;

        internal WaxTrappedAir(float spacing = WaxFluidSimulation.Spacing)
        {
            this.spacing = spacing;
            CoverageRadius = spacing * 0.91f;
            coverageHeads = new int[Mathf.CeilToInt(-2f * CoverageZOrigin / CoverageRadius) + 1];
        }
        private int[] coverageNext = Array.Empty<int>();

        private Vector3[] localPoints = Array.Empty<Vector3>();
        private float[] volumes = Array.Empty<float>();
        private bool[] occupied = Array.Empty<bool>();
        private bool[] trapped = Array.Empty<bool>();
        private bool[] nextTrapped = Array.Empty<bool>();
        private bool[] visited = Array.Empty<bool>();
        private int[] queue = Array.Empty<int>();
        private IComparer<int> compressionOrder;
        private int across;
        private int along;
        private float width;
        private readonly float[] sectionVolume = new float[Sections];
        private readonly float[] sectionFilled = new float[Sections];
        private readonly float[] sectionAir = new float[Sections];

        internal bool HasSample { get; private set; }
        internal float FillFraction { get; private set; }
        internal float RawFillFraction { get; private set; }
        internal float AirVolume { get; private set; }
        internal Vector3 AirLocalCenter { get; private set; } // x,z = ヘッド中心基準、y = 溝入口からの深さ。
        internal float TotalVolume { get; private set; }
        internal int SampleCount => localPoints.Length;
        internal Vector3 LocalPoint(int index) => localPoints[index];
        internal bool IsTrapped(int index) => trapped[index];
        internal float SectionFill(int section) => sectionVolume[section] > 0f
            ? sectionFilled[section] / sectionVolume[section] : 0f;
        internal float SectionAir(int section) => sectionAir[section];

        internal void Reset()
        {
            Array.Clear(trapped, 0, trapped.Length);
            Array.Clear(sectionFilled, 0, Sections);
            Array.Clear(sectionAir, 0, Sections);
            HasSample = false;
            FillFraction = RawFillFraction = AirVolume = 0f;
            AirLocalCenter = Vector3.zero;
        }

        internal void Sample(ReadOnlySpan<Vector4> particles, float grooveWidth, bool closedEnds,
            float height, float tilt, float offset)
        {
            if (localPoints.Length == 0 || width != grooveWidth) BuildGrid(grooveWidth);
            IndexCoverage(particles);
            Array.Clear(visited, 0, visited.Length);
            Array.Clear(nextTrapped, 0, nextTrapped.Length);
            float slope = Mathf.Tan(tilt);
            int tail = 0;
            for (int i = 0; i < localPoints.Length; i++)
            {
                Vector3 local = localPoints[i];
                occupied[i] = Covered(particles, World(local, height, slope, offset));
            }
            // 壁と天井は不通。下面は蝋または床で塞がれていない場所だけ外気につながる。
            // 開放端は大気へ通じる排気口、閉塞端は仮想のふた（計測モデル内の境界）。
            for (int i = 0; i < localPoints.Length; i++)
            {
                int z = i / across % along;
                int y = i / (across * along);
                Vector3 mouth = localPoints[i];
                mouth.y = -spacing * 0.5f; // 仮: 入口の半粒子間隔下で封止を調べる。
                Vector3 worldMouth = World(mouth, height, slope, offset);
                bool openMouth = y == 0 && worldMouth.y > 0f && !Covered(particles, worldMouth);
                if (openMouth || (!closedEnds && (z == 0 || z == along - 1))) Enqueue(i, ref tail);
            }
            Flood(ref tail);
            // 外気の探索で未訪問の空気セルを成分ごとに集め、閉鎖時の位置と体積を保存する。
            for (int i = 0; i < localPoints.Length; i++)
            {
                if (visited[i] || (occupied[i] && !trapped[i])) continue;
                tail = 0;
                Enqueue(i, ref tail);
                Flood(ref tail);
                int retained = 0;
                for (int q = 0; q < tail; q++)
                {
                    int cell = queue[q];
                    if (!trapped[cell]) continue;
                    nextTrapped[cell] = true;
                    retained++;
                }
                // 既に検出した空気は、粒子が入ってきても消さない。外気への経路が開けば解放する。
                // 新しい成分だけ天井側・中央寄りへ仮圧縮。注ぐ前からある気泡は生成・移流しない。
                if (retained > 0) continue;
                int remaining = Mathf.CeilToInt(tail * RemainingAirFraction);
                Array.Sort(queue, 0, tail, compressionOrder);
                for (int q = 0; q < remaining; q++) nextTrapped[queue[q]] = true;
            }
            Array.Copy(nextTrapped, trapped, trapped.Length);
            Summarize();
        }

        private void BuildGrid(float grooveWidth)
        {
            width = grooveWidth;
            across = Mathf.Max(1, Mathf.CeilToInt(width / spacing));
            along = Mathf.CeilToInt(2f * WaxFluidSimulation.StampRadius / spacing);
            int count = across * along * DepthSamples;
            localPoints = new Vector3[count];
            volumes = new float[count];
            occupied = new bool[count];
            trapped = new bool[count];
            nextTrapped = new bool[count];
            visited = new bool[count];
            queue = new int[count];
            compressionOrder = Comparer<int>.Create(CompareCompressionCells);
            Array.Clear(sectionVolume, 0, Sections);
            TotalVolume = 0f;
            float dx = width / across;
            float dy = WaxFluidSimulation.GrooveDepth / DepthSamples;
            for (int y = 0; y < DepthSamples; y++)
            for (int z = 0; z < along; z++)
            for (int x = 0; x < across; x++)
            {
                int i = (y * along + z) * across + x;
                float localX = -width * 0.5f + (x + 0.5f) * dx;
                float halfLength = Mathf.Sqrt(WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius - localX * localX);
                float dz = 2f * halfLength / along;
                localPoints[i] = new Vector3(localX, (y + 0.5f) * dy, -halfLength + (z + 0.5f) * dz);
                volumes[i] = dx * dy * dz; // 仮: 円形端を各横断列の中点で近似した1セルの体積 (mm³)。
                TotalVolume += volumes[i];
                sectionVolume[SectionOf(i)] += volumes[i];
            }
            Reset();
        }

        private static Vector3 World(Vector3 local, float height, float slope, float offset)
            => new(local.x + offset, height + slope * local.x + local.y, local.z);

        private int SectionOf(int cell) => Mathf.Clamp(Mathf.FloorToInt(
            (localPoints[cell].z + WaxFluidSimulation.StampRadius) / (2f * WaxFluidSimulation.StampRadius) * Sections), 0, Sections - 1);

        private int CompareCompressionCells(int a, int b)
        {
            int depth = localPoints[b].y.CompareTo(localPoints[a].y);
            if (depth != 0) return depth;
            int center = localPoints[a].sqrMagnitude.CompareTo(localPoints[b].sqrMagnitude);
            return center != 0 ? center : a.CompareTo(b);
        }

        private int CoverageBin(float z) => Mathf.FloorToInt((z - CoverageZOrigin) / CoverageRadius);

        private void IndexCoverage(ReadOnlySpan<Vector4> particles)
        {
            // All groove samples lie within the head radius in z. Particles outside
            // this padded interval cannot pass the existing 3D coverage test.
            Array.Fill(coverageHeads, -1);
            if (coverageNext.Length < particles.Length) Array.Resize(ref coverageNext, particles.Length);
            for (int i = 0; i < particles.Length; i++)
            {
                int bin = CoverageBin(particles[i].z);
                if (bin < 0 || bin >= coverageHeads.Length) continue;
                coverageNext[i] = coverageHeads[bin];
                coverageHeads[bin] = i;
            }
        }

        private bool Covered(ReadOnlySpan<Vector4> particles, Vector3 point)
        {
            float radiusSquared = CoverageRadius * CoverageRadius;
            int first = Mathf.Max(0, CoverageBin(point.z - CoverageRadius));
            int last = Mathf.Min(coverageHeads.Length - 1, CoverageBin(point.z + CoverageRadius));
            for (int bin = first; bin <= last; bin++)
            for (int i = coverageHeads[bin]; i >= 0; i = coverageNext[i])
            {
                Vector3 delta = (Vector3)particles[i] - point;
                if (delta.sqrMagnitude <= radiusSquared) return true;
            }
            return false;
        }

        private void Enqueue(int cell, ref int tail)
        {
            if (visited[cell] || (occupied[cell] && !trapped[cell])) return;
            visited[cell] = true;
            queue[tail++] = cell;
        }

        private void Flood(ref int tail)
        {
            for (int head = 0; head < tail; head++)
            {
                int cell = queue[head];
                int x = cell % across;
                int z = cell / across % along;
                int y = cell / (across * along);
                if (x > 0) Enqueue(cell - 1, ref tail);
                if (x + 1 < across) Enqueue(cell + 1, ref tail);
                if (z > 0) Enqueue(cell - across, ref tail);
                if (z + 1 < along) Enqueue(cell + across, ref tail);
                if (y > 0) Enqueue(cell - across * along, ref tail);
                if (y + 1 < DepthSamples) Enqueue(cell + across * along, ref tail);
            }
        }

        private void Summarize()
        {
            Array.Clear(sectionFilled, 0, Sections);
            Array.Clear(sectionAir, 0, Sections);
            float raw = 0f;
            float filled = 0f;
            AirVolume = 0f;
            AirLocalCenter = Vector3.zero;
            for (int i = 0; i < localPoints.Length; i++)
            {
                int section = SectionOf(i);
                if (occupied[i]) raw += volumes[i];
                if (occupied[i] && !trapped[i])
                {
                    filled += volumes[i];
                    sectionFilled[section] += volumes[i];
                }
                if (!trapped[i]) continue;
                AirVolume += volumes[i];
                AirLocalCenter += localPoints[i] * volumes[i];
                sectionAir[section] += volumes[i];
            }
            if (AirVolume > 0f) AirLocalCenter /= AirVolume;
            RawFillFraction = Mathf.Clamp01(raw / TotalVolume);
            FillFraction = Mathf.Clamp01(filled / TotalVolume);
            HasSample = true;
        }
    }
}
