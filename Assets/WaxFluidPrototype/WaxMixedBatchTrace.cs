#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 239b4 の粒子番号は注ぎの捕捉時に詰め直される。履歴は放出時の番号で保持する。
    internal sealed class WaxMixedBatchTrace
    {
        private readonly WaxFluidSimulation fluid;
        private readonly Vector4[] thermal;
        private readonly Vector4[] positions;
        private readonly int[] originalIds;
        private readonly string[] firstSolid;
        private readonly int[] exitSteps;
        private readonly float[] exitTemperatures;
        private readonly Vector4[] pressStart;
        private readonly List<(string stage, Vector4[] states)> history = new();

        internal WaxMixedBatchTrace(WaxFluidSimulation fluid, int capacity)
        {
            this.fluid = fluid;
            thermal = new Vector4[capacity];
            positions = new Vector4[capacity];
            originalIds = Enumerable.Range(0, capacity).ToArray();
            firstSolid = new string[capacity];
            exitSteps = new int[capacity];
            exitTemperatures = new float[capacity];
            pressStart = new Vector4[capacity];
        }

        // 各固定ステップで初回固化を記録し、温度と相の全粒子スナップショットは段階の境界だけ残す。
        internal void Sample(string stage, int step, bool boundary = false, bool pouring = false)
        {
            int count = fluid.Count;
            if (count == 0) return;
            fluid.ThermalState.GetData(thermal, 0, 0, count);
            if (pouring) fluid.Positions.GetData(positions, 0, 0, count);
            for (int i = 0; i < count; i++)
            {
                int id = originalIds[i];
                if (pouring && positions[i].w == 1f && exitSteps[id] == 0)
                {
                    exitSteps[id] = step;
                    exitTemperatures[id] = thermal[i].x;
                }
                if (thermal[i].z > 0.5f && firstSolid[id] == null)
                    firstSolid[id] = $"{stage}#{step}({thermal[i].x:F2}℃)";
            }
            if (boundary) history.Add((stage, thermal.Take(count).ToArray()));
        }

        internal void Capture(Vector4[] beforeCapture)
        {
            int count = 0;
            for (int i = 0; i < beforeCapture.Length; i++)
            {
                // CapturePouredWax はトレイ外と匙内の粒子を除き、元の順序で詰める。
                if (beforeCapture[i].w >= 0.5f && beforeCapture[i].w < WaxFluidSimulation.OutsideTrayParticle)
                    originalIds[count++] = i;
            }
            if (count != fluid.Count) throw new InvalidOperationException("239b4 捕捉前後の粒子対応が不一致です。");
            Sample("押印前", 0);
            Array.Copy(thermal, pressStart, count);
        }

        internal string Format(Texture2D heightfield, Vector4[] beforeMotion, float height, int step,
            IEnumerable<int> supportingIds)
        {
            int count = fluid.Count;
            var kinds = new uint[count];
            fluid.ReadParticleKinds(kinds);
            fluid.Positions.GetData(positions, 0, 0, count);
            var before = new Connections(fluid, heightfield, beforeMotion, thermal, height);
            var after = new Connections(fluid, heightfield, positions, thermal, height);
            var supports = supportingIds.ToArray();
            string Timing(int i) => pressStart[i].z > 0.5f ? "押印前固体" : "押印中固化";
            var groups = supports.GroupBy(i => $"{(WaxKind)kinds[i]}/{Timing(i)}/{before.State(i)}")
                .Select(g => $"{g.Key}={g.Count()}");
            var stages = supports.GroupBy(i => firstSolid[originalIds[i]]?.Split('#')[0] ?? "NA")
                .Select(g => $"{g.Key}={g.Count()}");

            string Describe(int i, Vector4 p, Connections connections)
            {
                int id = originalIds[i];
                var temperatures = history.Where(s => id < s.states.Length)
                    .Select(s => $"{s.stage}={s.states[id].x:F2}{(s.states[id].z > 0.5f ? "固" : "液")}");
                string exit = exitSteps[id] > 0 ? $"{exitSteps[id]}({exitTemperatures[id]:F2}℃)" : "NA";
                return $"ID={id}→{i} {(WaxKind)kinds[i]} top={p.y + fluid.CollisionRadius:F4}mm "
                    + $"{connections.State(i)} 池接地={connections.PoolGrounded(i)} 初流出step={exit} "
                    + $"初固化={firstSolid[id] ?? "NA"} [{string.Join(" ", temperatures)} "
                    + $"押印前={pressStart[i].x:F2}{(pressStart[i].z > 0.5f ? "固" : "液")} "
                    + $"押印#{step}={thermal[i].x:F2}{(thermal[i].z > 0.5f ? "固" : "液")}]";
            }

            string Peak(Vector4[] source, Connections connections, bool solidOnly)
            {
                int peak = -1;
                float limit = WaxFluidSimulation.StampRadius + fluid.CollisionRadius;
                for (int i = 0; i < count; i++)
                {
                    Vector4 p = source[i];
                    if (p.w >= WaxFluidSimulation.OutsideTrayParticle || p.x * p.x + p.z * p.z >= limit * limit
                        || (solidOnly && thermal[i].z <= 0.5f)) continue;
                    if (peak < 0 || p.y > source[peak].y) peak = i;
                }
                return peak < 0 ? "NA" : Describe(peak, source[peak], connections);
            }

            var lines = new List<string>
            {
                $"支持粒子の初固化段階 [{string.Join(", ", stages)}]",
                $"支持粒子の種類・押印開始時の相・固定状態 [{string.Join(", ", groups)}]",
                $"移動前 最高top {Peak(beforeMotion, before, false)}",
                $"移動後 最高top {Peak(positions, after, false)}",
                $"移動後 最高固体top {Peak(positions, after, true)}"
            };
            foreach (int i in supports)
                lines.Add($"支持 {Timing(i)} {Describe(i, beforeMotion[i], before)}");
            return string.Join("\n", lines);
        }

        // InitSolidSupport / PropagateSolidSupport の距離と伝播上限を再現する。
        // 床からの固体経路、ヘッドからの固体経路、液体を含む池の接地を別々に辿る。
        private sealed class Connections
        {
            private readonly Vector4[] thermal;
            private readonly bool[] floor;
            private readonly bool[] head;
            private readonly bool[] pool;

            internal Connections(WaxFluidSimulation fluid, Texture2D heightfield, Vector4[] positions,
                Vector4[] thermal, float height)
            {
                this.thermal = thermal;
                int count = fluid.Count;
                float distance = fluid.NeighborSupport;
                float floorHeight = WaxFluidSimulation.DomainMin.y + fluid.CollisionRadius + 0.001f;
                var cells = new Dictionary<Vector3Int, List<int>>();
                var floorSeeds = new List<int>();
                var headSeeds = new List<int>();
                for (int i = 0; i < count; i++)
                {
                    Vector4 p = positions[i];
                    if (p.w < 0.5f || p.w >= WaxFluidSimulation.OutsideTrayParticle) continue;
                    var cell = Vector3Int.FloorToInt((Vector3)p / distance);
                    if (!cells.TryGetValue(cell, out var ids)) cells[cell] = ids = new List<int>();
                    ids.Add(i);
                    if (p.y <= floorHeight) floorSeeds.Add(i);
                    var xz = new Vector2(p.x, p.z);
                    if (thermal[i].z <= 0.5f || xz.sqrMagnitude >= WaxFluidSimulation.StampRadius * WaxFluidSimulation.StampRadius)
                        continue;
                    float ceiling = height - fluid.CollisionRadius + WaxStampHeightfield.Sample(heightfield, xz);
                    if (Mathf.Abs(ceiling - p.y) < WaxFluidSimulation.HeadAdhesionRange) headSeeds.Add(i);
                }

                bool[] Traverse(List<int> seeds, bool solidOnly)
                {
                    var visited = new bool[count];
                    var queue = new Queue<(int id, int depth)>();
                    foreach (int id in seeds)
                    {
                        if (solidOnly && thermal[id].z <= 0.5f) continue;
                        visited[id] = true;
                        queue.Enqueue((id, 0));
                    }
                    while (queue.Count > 0)
                    {
                        var (id, depth) = queue.Dequeue();
                        if (solidOnly && depth >= WaxFluidSimulation.SolidSupportPropagationPasses) continue;
                        Vector3 point = positions[id];
                        var cell = Vector3Int.FloorToInt(point / distance);
                        for (int z = -1; z <= 1; z++)
                        for (int y = -1; y <= 1; y++)
                        for (int x = -1; x <= 1; x++)
                        {
                            if (!cells.TryGetValue(cell + new Vector3Int(x, y, z), out var neighbors)) continue;
                            foreach (int other in neighbors)
                            {
                                if (visited[other] || (solidOnly && thermal[other].z <= 0.5f)
                                    || ((Vector3)positions[other] - point).sqrMagnitude >= distance * distance) continue;
                                visited[other] = true;
                                queue.Enqueue((other, depth + 1));
                            }
                        }
                    }
                    return visited;
                }

                floor = Traverse(floorSeeds, true);
                head = Traverse(headSeeds, true);
                pool = Traverse(floorSeeds, false);
            }

            internal bool PoolGrounded(int i) => pool[i];

            internal string State(int i)
            {
                if (thermal[i].z <= 0.5f) return "液体";
                if (floor[i]) return "接地連結";
                return head[i] ? "ヘッド固定のみ" : "可動固体";
            }
        }
    }
}
#endif
