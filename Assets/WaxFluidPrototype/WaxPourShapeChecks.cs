#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // Observations only. No stamp, cooling overrides or circularity pass threshold.
    public static class WaxPourShapeChecks
    {
        private const int Directions = 16;
        private const float Spacing = WaxFluidSimulation.Spacing;
        private const float Radius = WaxFluidSimulation.ParticleRadius;
        private const float SectorAngle = 2f * Mathf.PI / Directions;

        [MenuItem("シーリングワックス/検証/11-1 実注ぎの円形度（押印前）")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "流体またはスプーンのシェーダーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            using var stage = new WaxMeltingStage(null, lit, fluid);
            CheckPoolSelection();
            Observe(fluid, stage, 80f, false);
            Observe(fluid, stage, 80f, true);
            Observe(fluid, stage, 40f, false);
            Observe(fluid, stage, 80f, false, returnAt: 2f);
        }

        private static void Observe(WaxFluidSimulation fluid, WaxMeltingStage stage, float speed, bool move,
            float returnAt = 12f)
        {
            const float dt = WaxFluidSimulation.StepSeconds;
            fluid.ResetMelting();
            stage.ResetTools();
            var beads = new WaxBeadMelting { Heating = true };
            Require(beads.AddBatch(), "診断用のビーズを投入できません。");
            bool Emit(int bead, int first, int count) => stage.Emit(bead, first, count, beads.Temperature, beads);
            void Advance()
            {
                beads.Step(dt, fluid.Kind, Emit);
                fluid.SetSpoonTemperature(beads.SpoonTemperature);
                fluid.Step(false, 28f, 0f);
            }
            for (int step = 0; step < 2400 && beads.SolidGrams > 0m; step++) Advance();
            Require(beads.SolidGrams == 0m, "診断用のビーズが溶け切りません。");
            fluid.ReadThermalSummary();
            string trial = $"{speed}°/s、X={(move ? "1秒時点で+2mm移動" : "0mm固定")}";
            trial += $"、{returnAt:F1}秒まで傾ける";
            Debug.Log($"[11-1] {trial}、0→75°で保持、戻す場合は同じ速さ、{fluid.Kind} / {fluid.BaseKind}、"
                + $"傾け始め t=0、初温 {fluid.Temperature:F2}℃、投入 {beads.InputGrams}g。"
                + "0.10秒刻みの初観測を固化開始とする。幅と支持半径は粒子中心、リップは各扇形の外端から1.5mm以内。");

            var thermal = new Vector4[fluid.Count];
            Vector4[] previous = Positions(fluid);
            var firstSolid = new float[Directions];
            Array.Fill(firstSolid, float.NaN);
            float poolSolid = float.NaN;
            float tilt = 0f;
            float offset = 0f;
            bool landed = false;
            float firstOut = float.NaN, lastOut = float.NaN;
            int lastCount = 0;
            var previousMembers = new HashSet<int>();
            int interval = Mathf.RoundToInt(0.1f / dt);
            for (int step = 1; step <= 120 * interval; step++)
            {
                float time = step * dt;
                float angle = time <= returnAt ? Mathf.Min(75f, speed * time)
                    : Mathf.Max(0f, 75f - speed * (time - returnAt));
                float x = move && time >= 1f ? 2f : 0f;
                if (angle != tilt || x != offset) fluid.SetSpoonPose(angle, x);
                tilt = angle;
                offset = x;
                Advance();
                if (step % interval != 0) continue;

                Vector4[] positions = Positions(fluid);
                fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
                List<int> pool = MainPool(positions, previous, out int poured);
                previous = positions;
                if (poured > lastCount)
                {
                    if (lastCount == 0) firstOut = time;
                    lastOut = time;
                    lastCount = poured;
                }
                if (pool.Count == 0) continue;
                // Do not carry the first freeze of a separate early splash into the main pour.
                bool changedPool = landed && !previousMembers.Overlaps(pool);
                if (changedPool)
                {
                    Array.Fill(firstSolid, float.NaN);
                    poolSolid = float.NaN;
                    Debug.Log($"[11-1] {trial} t={time:F2}s、最大の接地群が交代したため固化開始を再計測。");
                }
                previousMembers.Clear();
                previousMembers.UnionWith(pool);
                bool log = !landed || changedPool || step % (5 * interval) == 0;
                landed = true;
                Measure(positions, thermal, pool, time, firstSolid, ref poolSolid, log
                    ? $"[11-1] {trial} t={time:F2}s、傾き {angle:F1}°、X={x:F1}mm、流出 {poured}粒子"
                        + $" ({poured * WaxBeadMelting.GramsPerParticle:F4}g)、主プール {pool.Count}粒子"
                    : null);
            }
            Require(landed, "床につながった主プールを観測できませんでした。");
            Debug.Log($"[11-1] {trial}、流出を観測した時刻 {firstOut:F2}～{lastOut:F2}s、"
                + $"12秒時点 {lastCount}粒子 ({lastCount * WaxBeadMelting.GramsPerParticle:F4}g)。");
        }

        private static void CheckPoolSelection()
        {
            var p = new[]
            {
                new Vector4(0f, Radius, 0f, 1f), new Vector4(Spacing, Radius, 0f, 1f),
                new Vector4(0f, Radius + Spacing, 0f, 1f),
                new Vector4(-Spacing, Radius, 0f, 0f), // still in spoon
                new Vector4(6f, Radius, 0f, 1f), // separate splash
                new Vector4(0f, Radius + 2f * Spacing, 0f, 1f), // descending into pool
                new Vector4(0f, 8f, 0f, 1f) // detached drop
            };
            var previous = (Vector4[])p.Clone();
            previous[5].y += 2f * Spacing;
            var pool = MainPool(p, previous, out int poured);
            Require(poured == 6 && pool.Count == 3 && pool.Contains(0) && pool.Contains(1) && pool.Contains(2),
                "主プールの抽出で未着地、飛沫、スプーン残量を分離できません。");
        }

        // Flood from floor contacts only. Detached spray and smaller puddles never join the largest component.
        private static List<int> MainPool(Vector4[] p, Vector4[] previous, out int poured)
        {
            const float link = 1.4f * Spacing;
            Vector3Int Cell(int i) => Vector3Int.FloorToInt((Vector3)p[i] / link);
            var heads = new Dictionary<Vector3Int, int>();
            var next = new int[p.Length];
            var seen = new bool[p.Length];
            poured = 0;
            for (int i = 0; i < p.Length; i++)
            {
                if (p[i].w < 0.5f) continue;
                poured++;
                // A continuous falling filament may touch the pool before landing. Above the
                // contact layer, omit particles travelling vertically over one spacing per sample.
                if (p[i].y > Radius + 0.05f && Mathf.Abs(p[i].y - previous[i].y) > Spacing) continue;
                Vector3Int cell = Cell(i);
                next[i] = heads.TryGetValue(cell, out int head) ? head : -1;
                heads[cell] = i;
            }

            var largest = new List<int>();
            for (int seed = 0; seed < p.Length; seed++)
            {
                if (seen[seed] || p[seed].w < 0.5f || p[seed].y > Radius + 0.05f) continue;
                var group = new List<int> { seed };
                seen[seed] = true;
                for (int k = 0; k < group.Count; k++)
                {
                    int i = group[k];
                    Vector3Int cell = Cell(i);
                    for (int z = -1; z <= 1; z++)
                    for (int y = -1; y <= 1; y++)
                    for (int x = -1; x <= 1; x++)
                    {
                        if (!heads.TryGetValue(cell + new Vector3Int(x, y, z), out int head)) continue;
                        for (int j = head; j >= 0; j = next[j])
                        {
                            if (seen[j] || ((Vector3)(p[i] - p[j])).sqrMagnitude > link * link) continue;
                            seen[j] = true;
                            group.Add(j);
                        }
                    }
                }
                if (group.Count > largest.Count) largest = group;
            }
            return largest;
        }

        private static void Measure(Vector4[] p, Vector4[] thermal, List<int> pool, float time,
            float[] firstSolid, ref float poolSolid, string label)
        {
            Vector3 center = Vector3.zero;
            Vector2 heat = Vector2.zero;
            foreach (int i in pool)
            {
                center += (Vector3)p[i];
                heat += new Vector2(thermal[i].x, thermal[i].w);
                if (thermal[i].z > 0.5f && float.IsNaN(poolSolid)) poolSolid = time;
            }
            center /= pool.Count;
            heat /= pool.Count;
            Vector2 Delta(int i) => new(p[i].x - center.x, p[i].z - center.z);
            int Sector(Vector2 d) => (Mathf.RoundToInt(Mathf.Atan2(d.y, d.x) / SectorAngle) + Directions) % Directions;
            var outer = new float[Directions];
            var support = new float[Directions];
            var axes = new Vector2[Directions];
            for (int a = 0; a < Directions; a++)
                axes[a] = new Vector2(Mathf.Cos(a * SectorAngle), Mathf.Sin(a * SectorAngle));
            float xx = 0f, xz = 0f, zz = 0f;
            foreach (int i in pool)
            {
                Vector2 d = Delta(i);
                int sector = Sector(d);
                outer[sector] = Mathf.Max(outer[sector], d.magnitude);
                if (label == null) continue;
                xx += d.x * d.x;
                zz += d.y * d.y;
                xz += d.x * d.y;
                for (int a = 0; a < Directions; a++)
                    support[a] = Mathf.Max(support[a], Vector2.Dot(d, axes[a]));
            }

            var peaks = new int[Directions];
            Array.Fill(peaks, -1);
            foreach (int i in pool)
            {
                Vector2 d = Delta(i);
                int a = Sector(d);
                if (d.magnitude < outer[a] - 2f * Spacing) continue;
                if (peaks[a] < 0 || p[i].y > p[peaks[a]].y) peaks[a] = i;
                if (thermal[i].z > 0.5f && float.IsNaN(firstSolid[a])) firstSolid[a] = time;
            }
            if (label == null) return;
            var rows = new StringBuilder("方位° / 支持半径mm / リップ頂部mm / 頂部℃ / 露出 / 縁の固化開始s（未観測はNaN）");
            int count = 0;
            float sum = 0f, squared = 0f;
            for (int a = 0; a < Directions; a++)
            {
                int i = peaks[a];
                rows.Append($"\n{a * 360f / Directions:F1} / {support[a]:F3} / ");
                if (i < 0) { rows.Append("未着地"); continue; }
                float height = p[i].y + Radius;
                sum += height;
                squared += height * height;
                count++;
                rows.Append($"{height:F3} / {thermal[i].x:F2} / {thermal[i].w:F3} / {firstSolid[a]:F2}");
            }
            float mean = sum / count;
            float sigma = Mathf.Sqrt(Mathf.Max(0f, squared / count - mean * mean));
            float axis = 0.5f * Mathf.Atan2(2f * xz, xx - zz) * Mathf.Rad2Deg;
            float min = Mathf.Min(support), max = Mathf.Max(support);
            Debug.Log($"{label}、重心 XYZ {center:F3}mm、支持半径 {min:F3}～{max:F3}mm、"
                + $"円形度 {(max > 0f ? min / max : float.NaN):F4}、幅 X/Z {support[0] + support[8]:F3}/{support[4] + support[12]:F3}mm、"
                + $"主軸 (+X→+Z) {axis:F2}°、リップ平均±σ {mean:F3}±{sigma:F3}mm ({count}/16)、"
                + $"平均 {heat.x:F2}℃、露出 {heat.y:F3}、固化開始 {poolSolid:F2}s\n{rows}");
        }
    }
}
#endif
