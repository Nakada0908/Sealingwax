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

        [MenuItem("シーリングワックス/検証/過去の検証/11-1 実注ぎの円形度（押印前）")]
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
            CheckMeasurements();
            CheckExposureProbe();
            Observe(fluid, stage, 80f, false);
            Observe(fluid, stage, 80f, true);
            Observe(fluid, stage, 40f, false);
            Debug.Log("[11-1] 旧固定台での変更前PC実測（比較用、合否判定なし）"
                + " t=12.00s、重心X 1.290mm、円形度 0.7320、リップ頂部 4.790±1.506mm。");
            Observe(fluid, stage, 80f, false, returnAt: 2f);
        }

        private static void Observe(WaxFluidSimulation fluid, WaxMeltingStage stage, float speed, bool move,
            float returnAt = 12f)
        {
            const float dt = WaxFluidSimulation.StepSeconds;
            fluid.SetBaseKind(WaxBaseKind.Marble);
            fluid.SetBaseThermal(WaxThermalModel.DefaultBaseTemperature, WaxThermalModel.DefaultBaseCapacityRatio,
                WaxThermalModel.DefaultBaseCooling);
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
            Require(fluid.BaseTemperature == fluid.BaseInitialTemperature, "11-1 試行の流出前に台が予熱されています。");
            string trial = $"{speed}°/s、X={(move ? "1秒時点で+2mm移動" : "0mm固定")}";
            trial += $"、{returnAt:F1}秒まで傾ける";
            Debug.Log($"[11-1] {trial}、0→75°で保持、戻す場合は同じ速さ、{fluid.Kind} / {fluid.BaseKind}、"
                + $"台の初温 {fluid.BaseTemperature:F1}℃（予熱なし）、容量比 {fluid.BaseCapacityRatio:F2}、放熱 {fluid.BaseCooling:F3}/秒、"
                + $"接触 {fluid.MarbleExchange:F2}/秒、冷却緩和={fluid.FreshPourCooling} λ={fluid.HeatConduction:F1}、"
                + $"傾け始め t=0、初温 {fluid.Temperature:F2}℃、投入 {beads.InputGrams}g。"
                + "0.10秒刻みの初観測を固化開始とする。幅と支持半径は粒子中心、リップは各扇形の外端から1.5mm以内。"
                + "リップが5粒子未満の方位は上位5平均とそのσから除外。赤比率は混色後の赤の質量割合。");

            var thermal = new Vector4[fluid.Count];
            var colors = new Vector3Int[fluid.Count];
            Vector4[] previous = Positions(fluid);
            var firstSolid = new float[Directions];
            Array.Fill(firstSolid, float.NaN);
            float poolSolid = float.NaN;
            float halfSolid = float.NaN, releaseFraction = float.NaN;
            float tilt = 0f;
            float offsetX = 0f;
            float offsetZ = 0f;
            float pourScanElapsed = 0f;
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
                Vector2 scan;
                if (angle > 0f)
                {
                    pourScanElapsed += dt;
                    scan = WaxFluidSimulation.ComputePourScanOffset(angle, pourScanElapsed, fluid.PourScanEnabled);
                }
                else
                {
                    pourScanElapsed = 0f;
                    scan = Vector2.zero;
                }
                float totalX = x + scan.x;
                float totalZ = scan.y;
                if (angle != tilt || totalX != offsetX || totalZ != offsetZ)
                    fluid.SetSpoonPose(angle, totalX, totalZ);
                tilt = angle;
                offsetX = totalX;
                offsetZ = totalZ;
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
                    halfSolid = releaseFraction = float.NaN;
                    Debug.Log($"[11-1] {trial} t={time:F2}s、最大の接地群が交代したため固化開始を再計測。");
                }
                previousMembers.Clear();
                previousMembers.UnionWith(pool);
                int frozen = 0;
                foreach (int i in pool)
                    if (thermal[i].z > 0.5f) frozen++;
                float fraction = frozen / (float)pool.Count;
                if (float.IsNaN(halfSolid) && fraction >= 0.5f) halfSolid = time;
                if (float.IsNaN(releaseFraction) && fraction >= WaxFluidSimulation.DefaultHeadReleaseSolidFraction)
                    releaseFraction = time;
                bool log = !landed || changedPool || step % (5 * interval) == 0;
                landed = true;
                if (log) fluid.ColorUnits.GetData(colors, 0, 0, colors.Length);
                Measure(positions, thermal, colors, pool, time, firstSolid, ref poolSolid, log
                    ? $"[11-1] {trial} t={time:F2}s、傾き {angle:F1}°、X={x:F1}mm、流出 {poured}粒子"
                        + $" ({poured * WaxBeadMelting.GramsPerParticle:F4}g)、主プール {pool.Count}粒子"
                        + $" 台 {fluid.ReadBaseTemperature():F2}℃、固化 {fraction:P1}、50%/98%初観測 {halfSolid:F2}/{releaseFraction:F2}s"
                    : null);
            }
            Require(landed, "床につながった主プールを観測できませんでした。");
            float finalBase = fluid.ReadBaseTemperature();
            Require(finalBase > fluid.BaseInitialTemperature, "11-1 主プールから台へ熱が伝わりません。");
            Debug.Log($"[11-1] {trial}、流出を観測した時刻 {firstOut:F2}～{lastOut:F2}s、"
                + $"12秒時点 台 {finalBase:F2}℃、{lastCount}粒子 ({lastCount * WaxBeadMelting.GramsPerParticle:F4}g)。");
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
        internal static List<int> MainPool(Vector4[] p, Vector4[] previous, out int poured)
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

        // 押印前だけの診断。液体・固体とも現在位置からEを再計算し、GPUに保存された値と比べる。
        // 支持半径内で各軸の正負45°以内に流出済みの近傍がある粒子を「内部候補」とする。
        // 空気への連通そのものは判定できない。分類は描画・流動・熱交換へ戻さない。
        private sealed class ExposureProbe
        {
            private const float Support = WaxFluidSimulation.Support;
            private readonly Dictionary<Vector3Int, int> heads = new();
            private readonly int[] next;
            private readonly Vector4[] p;

            internal ExposureProbe(Vector4[] positions)
            {
                p = positions;
                next = new int[p.Length];
                for (int i = 0; i < p.Length; i++)
                {
                    Vector3Int cell = Cell(i);
                    next[i] = heads.TryGetValue(cell, out int head) ? head : -1;
                    heads[cell] = i;
                }
            }

            private Vector3Int Cell(int i) => Vector3Int.FloorToInt((Vector3)p[i] / Support);

            internal (float sum, float exposure, bool inside, bool sparse) Sample(int i)
            {
                float sum = 0f;
                int sides = 0;
                Vector3 outward = Vector3.zero;
                Vector3Int cell = Cell(i);
                for (int z = -1; z <= 1; z++)
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    if (!heads.TryGetValue(cell + new Vector3Int(x, y, z), out int head)) continue;
                    for (int j = head; j >= 0; j = next[j])
                    {
                        Vector3 d = p[i] - p[j];
                        float d2 = d.sqrMagnitude;
                        if (j == i || d2 >= Support * Support) continue;
                        float q = 1f - d2 / (Support * Support);
                        float weight = q * q * q;
                        sum += weight;
                        outward += weight * d;
                        if (p[j].w < 0.5f || d2 == 0f) continue;
                        if (2f * d.x * d.x > d2) sides |= d.x > 0f ? 1 : 2;
                        if (2f * d.y * d.y > d2) sides |= d.y > 0f ? 4 : 8;
                        if (2f * d.z * d.z > d2) sides |= d.z > 0f ? 16 : 32;
                    }
                }
                outward /= Mathf.Max(1f, sum) * Spacing;
                if (outward.y < 0f) outward.y *= Mathf.Clamp01((p[i].y - Radius) / Spacing);
                float sparse = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(2.2f, 3.15f, sum));
                float lean = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.10f, 0.30f, outward.magnitude));
                return (sum, Mathf.Max(sparse, lean), sides == 63, sparse > lean);
            }
        }

        private static void CheckExposureProbe()
        {
            var p = new Vector4[27];
            int index = 0;
            for (int z = -1; z <= 1; z++)
            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
                p[index++] = new Vector4(x, y, z, 0f) * (1.15f * Spacing) + new Vector4(0f, 8f, 0f, 1f);
            var center = new ExposureProbe(p).Sample(13);
            Require(center.inside && center.sparse && center.exposure > 0.75f, "疎な内部候補を検出できません。");
            Debug.Log($"[11-1] 1.15間隔の格子中心 S={center.sum:F4} E={center.exposure:F4}（露出診断の対照）");
        }

        internal static string ExposureReport(Vector4[] p, Vector4[] thermal, List<int> pool)
        {
            var probe = new ExposureProbe(p);
            int inside = 0, high = 0, moderate = 0, solids = 0, covered = 0;
            float sum = 0f, exposure = 0f, excess = 0f;
            foreach (int i in pool)
            {
                var now = probe.Sample(i);
                if (now.inside)
                {
                    inside++;
                    sum += now.sum;
                    exposure += now.exposure;
                    if (now.exposure > 0.25f && now.exposure < 0.75f) moderate++;
                    if (now.sparse && now.exposure >= 0.75f) high++;
                }
                if (thermal[i].z < 0.5f) continue;
                solids++;
                excess += Mathf.Max(0f, thermal[i].w - now.exposure);
                if (thermal[i].w >= 0.75f && now.exposure <= 0.25f) covered++;
            }
            string averages = inside > 0 ? $"平均 S={sum / inside:F3} E={exposure / inside:F3}" : "該当なし";
            return $"内部候補 {inside}/{pool.Count}（{averages}）、うち中露出 {moderate}、疎項でE≥0.75 {high}、"
                + $"固化後の被覆候補（保存E≥0.75・現在E≤0.25）{covered}/{solids}、"
                + $"固体の平均過剰露出 {excess / Mathf.Max(1, solids):F3}";
        }

        private static void Measure(Vector4[] p, Vector4[] thermal, Vector3Int[] colors, List<int> pool, float time,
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
            var sectorCount = new int[Directions];
            var sectorRed = new double[Directions];
            float xx = 0f, xz = 0f, zz = 0f;
            foreach (int i in pool)
            {
                Vector2 d = Delta(i);
                int sector = Sector(d);
                outer[sector] = Mathf.Max(outer[sector], d.magnitude);
                if (label == null) continue;
                sectorCount[sector]++;
                sectorRed[sector] += WaxParticleColor.ProjectRedGoldFraction(WaxParticleColor.ToColor(colors[i]));
                xx += d.x * d.x;
                zz += d.y * d.y;
                xz += d.x * d.y;
                for (int a = 0; a < Directions; a++)
                    support[a] = Mathf.Max(support[a], Vector2.Dot(d, axes[a]));
            }

            var peaks = new int[Directions];
            var lipHeights = new List<float>[Directions];
            Array.Fill(peaks, -1);
            foreach (int i in pool)
            {
                Vector2 d = Delta(i);
                int a = Sector(d);
                if (d.magnitude < outer[a] - 2f * Spacing) continue;
                if (label != null) (lipHeights[a] ??= new List<float>()).Add(p[i].y + Radius);
                if (peaks[a] < 0 || p[i].y > p[peaks[a]].y) peaks[a] = i;
                if (thermal[i].z > 0.5f && float.IsNaN(firstSolid[a])) firstSolid[a] = time;
            }
            if (label == null) return;
            var rows = new StringBuilder("方位° / 支持半径mm / リップ頂部mm / 上位5平均mm / 扇形全体の赤比率 / 頂部℃ / 露出 / 縁の固化開始s（未観測はNaN）");
            int count = 0, fiveCount = 0;
            float sum = 0f, squared = 0f, fiveSum = 0f, fiveSquared = 0f;
            for (int a = 0; a < Directions; a++)
            {
                int i = peaks[a];
                rows.Append($"\n{a * 360f / Directions:F1} / {support[a]:F3} / ");
                if (i < 0) { rows.Append("未着地"); continue; }
                float height = p[i].y + Radius;
                sum += height;
                squared += height * height;
                count++;
                float five = TopFive(lipHeights[a]);
                if (!float.IsNaN(five))
                {
                    fiveSum += five;
                    fiveSquared += five * five;
                    fiveCount++;
                }
                // Project linear RGB onto the red-gold axis to measure the red fraction in each sector.
                float ratio = (float)(sectorRed[a] / sectorCount[a]);
                rows.Append($"{height:F3} / {five:F3} / {ratio:F3} / {thermal[i].x:F2} / {thermal[i].w:F3} / {firstSolid[a]:F2}");
            }
            float mean = sum / count;
            float sigma = Mathf.Sqrt(Mathf.Max(0f, squared / count - mean * mean));
            float fiveMean = fiveCount > 0 ? fiveSum / fiveCount : float.NaN;
            float fiveSigma = fiveCount > 0
                ? Mathf.Sqrt(Mathf.Max(0f, fiveSquared / fiveCount - fiveMean * fiveMean)) : float.NaN;
            float axis = 0.5f * Mathf.Atan2(2f * xz, xx - zz) * Mathf.Rad2Deg;
            float min = Mathf.Min(support), max = Mathf.Max(support);
            Debug.Log($"{label}、重心 XYZ {center:F3}mm、支持半径 {min:F3}～{max:F3}mm、"
                + $"円形度 {(max > 0f ? min / max : float.NaN):F4}、幅 X/Z {support[0] + support[8]:F3}/{support[4] + support[12]:F3}mm、"
                + $"主軸 (+X→+Z) {axis:F2}°、リップ平均±σ {mean:F3}±{sigma:F3}mm ({count}/16)、"
                + $"上位5平均±σ {fiveMean:F3}±{fiveSigma:F3}mm ({fiveCount}/16)、"
                + $"平均 {heat.x:F2}℃、露出 {heat.y:F3}、固化開始 {poolSolid:F2}s\n"
                + ExposureReport(p, thermal, pool) + $"\n{rows}\n"
                + ColorSection(p, colors, pool, new Vector2(center.x, center.z), out _));
        }

        private static float TopFive(List<float> heights)
        {
            // Early, sparse sectors cannot contribute a five-particle sample.
            if (heights.Count < 5) return float.NaN;
            heights.Sort();
            float sum = 0f;
            for (int i = 1; i <= 5; i++) sum += heights[heights.Count - i];
            return sum / 5f;
        }

        private struct SectionBin
        {
            internal float Height;
            internal int Count;
            internal double Red;
            internal float Ratio => (float)(Red / Count);
        }

        internal static void LogPressedColorSection(WaxFluidSimulation fluid, UnityEngine.Object context)
        {
            Vector4[] positions = Positions(fluid);
            // After release, select the largest floor-connected group from a single snapshot.
            var pool = MainPool(positions, positions, out _);
            if (pool.Count == 0)
            {
                Debug.Log("[18 離型後の粒子] 色境界断面なし（接地した蝋なし）", context);
                return;
            }

            var colors = new Vector3Int[positions.Length];
            fluid.ColorUnits.GetData(colors, 0, 0, colors.Length);
            Vector2 center = Vector2.zero;
            foreach (int i in pool) center += new Vector2(positions[i].x, positions[i].z);
            Debug.Log("[18 離型後の粒子] " + ColorSection(positions, colors, pool, center / pool.Count, out _), context);
        }

        // Approximate the boundary normal by the vector between the color centroids.
        // Sample a two-spacing-wide strip through the pool center. Locate crossings from
        // the actual mixture in the strip, not the midpoint of the two centroids.
        private static string ColorSection(Vector4[] p, Vector3Int[] colors, List<int> pool, Vector2 center, out float maxRise)
        {
            maxRise = float.NaN;
            float maxStep = float.NaN;
            Vector2 Delta(int i) => new(p[i].x - center.x, p[i].z - center.y);
            Vector2 redSum = Vector2.zero, goldSum = Vector2.zero;
            float redMass = 0f, goldMass = 0f;
            foreach (int i in pool)
            {
                float fraction = WaxParticleColor.ProjectRedGoldFraction(WaxParticleColor.ToColor(colors[i]));
                Vector2 d = Delta(i);
                redMass += fraction;
                goldMass += 1f - fraction;
                redSum += d * fraction;
                goldSum += d * (1f - fraction);
            }
            if (redMass == 0f || goldMass == 0f) return "色境界断面なし（単色）";
            Vector2 axis = (goldSum / goldMass - redSum / redMass).normalized;
            if (axis == Vector2.zero) return "色境界断面なし（色重心が一致）";
            var bins = new Dictionary<int, SectionBin>();
            int first = int.MaxValue, last = int.MinValue;
            foreach (int i in pool)
            {
                Vector2 d = Delta(i);
                if (Mathf.Abs(d.x * axis.y - d.y * axis.x) > Spacing) continue;
                int k = Mathf.RoundToInt(Vector2.Dot(d, axis)); // 1 mm bins
                bins.TryGetValue(k, out SectionBin bin);
                bin.Height = Mathf.Max(bin.Height, p[i].y + Radius);
                bin.Red += WaxParticleColor.ProjectRedGoldFraction(WaxParticleColor.ToColor(colors[i]));
                bin.Count++;
                bins[k] = bin;
                first = Mathf.Min(first, k);
                last = Mathf.Max(last, k);
            }
            var profile = new StringBuilder($"赤→金の色重心軸 XZ {axis:F3}、主プール重心からの距離mm:最高点mm/赤比率（幅1.5mm）");
            var crossings = new StringBuilder();
            for (int k = first; k <= last; k++)
            {
                if (!bins.TryGetValue(k, out SectionBin bin)) { profile.Append($" {k}:欠測"); continue; }
                profile.Append($" {k}:{bin.Height:F3}/{bin.Ratio:F3}");
                if (bin.Ratio < 0.5f || !bins.TryGetValue(k + 1, out SectionBin next) || next.Ratio >= 0.5f) continue;
                crossings.Append($" 赤→金の50%境界 {k}～{k + 1}mm");
                if (bins.TryGetValue(k - 2, out SectionBin left) && bins.TryGetValue(k + 3, out SectionBin right))
                {
                    float rise = Mathf.Max(bin.Height, next.Height) - Mathf.Max(left.Height, right.Height);
                    float step = Mathf.Abs(left.Height - right.Height);
                    maxRise = float.IsNaN(maxRise) ? rise : Mathf.Max(maxRise, rise);
                    maxStep = float.IsNaN(maxStep) ? step : Mathf.Max(maxStep, step);
                    crossings.Append($"（境界の盛り上がり {rise:F3}mm、両側2mm先の高さの差 {step:F3}mm）");
                }
                else crossings.Append("（両側の高さ不足）");
            }
            profile.Append(crossings.Length == 0 ? " 赤→金の50%交差なし" : crossings.ToString());
            if (!float.IsNaN(maxRise))
                profile.Append($" maxRise {maxRise:F3}mm（1mm以上{(maxRise >= 1f ? "あり" : "なし")}）、最大段差 {maxStep:F3}mm");
            return profile.ToString();
        }

        private static void CheckMeasurements()
        {
            var heights = new List<float> { 7f, 1f, 2f, 4f };
            Require(float.IsNaN(TopFive(heights)), "5粒子未満の方位を平均に含めています。");
            heights.AddRange(new[] { 3f, 9f });
            Require(TopFive(heights) == 5f, "リップの上位5粒子を抽出できません。");

            // A boundary normal along Z, a known 1 mm ridge and taller particles outside the strip.
            var p = new Vector4[9];
            var colors = new Vector3Int[p.Length];
            var pool = new List<int>();
            for (int i = 0; i < 7; i++)
            {
                p[i] = new Vector4(0f, i == 3 ? 3f : 2f, i - 3f, 1f);
                colors[i] = i <= 3 ? WaxParticleColor.RedUnits : WaxParticleColor.GoldUnits;
                pool.Add(i);
            }
            p[7] = new Vector4(-2f, 6f, 0f, 1f);
            p[8] = new Vector4(2f, 6f, 0f, 1f);
            pool.Add(7);
            pool.Add(8);
            ColorSection(p, colors, pool, Vector2.zero, out float rise);
            Require(Mathf.Approximately(rise, 1f), "色境界の断面で既知の1mmの盛り上がりを測定できません。");
        }
    }
}
#endif
