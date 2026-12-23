#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private const float StickCheckHeight = WaxFluidSimulation.ReferencePressGap;
        private const float StickCheckShift = 1f;
        private const float StickCheckRange = WaxFluidSimulation.HeadAdhesionRange;

        [MenuItem("シーリングワックス/検証/過去の検証/10〜29/26 固化層のヘッドへのくっつき")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using (var fluid = new WaxFluidSimulation())
            {
                fluid.Initialize(shader);
                PressLiquidPool(fluid);
                Vector4[] before = Positions(fluid);
                Vector4[] thermal = FreezeContactAndDeepWax(fluid, before);
                // Drive the solver directly to exercise a full 1 mm shift after partial freezing.
                float height = fluid.Step(true, StickCheckHeight, 0f, StickCheckShift);
                Require(height == StickCheckHeight, "26 横移動中に押印高さが変わりました。");
                Vector4[] after = Positions(fluid);
                CheckStickFollowsHead(before, after, thermal, fluid.GrooveWidth);
                CheckLiquidDrag(before, after, thermal, fluid.GrooveWidth);
                CheckRimBias(before, after);
                CheckLockAtFullSolidification(fluid);
            }
            CheckReleaseUnaffected();
            Debug.Log("26 PASS 固化接触層の横移動、深い固化粒子の固定、横移動ロック、05-3 離型の回帰検証。");
        }

        private static void PressLiquidPool(WaxFluidSimulation fluid)
        {
            // A three-layer poured disk leaves a rim outside the head and room for liquid below the face.
            const float spacing = WaxFluidSimulation.Spacing;
            const float radius = WaxFluidSimulation.ParticleRadius;
            const float poolRadius = WaxFluidSimulation.StampRadius + 2f * spacing;
            int extent = Mathf.CeilToInt(poolRadius / spacing);
            var poured = new List<Vector4>();
            for (int z = -extent; z <= extent; z++)
            for (int x = -extent; x <= extent; x++)
            {
                var xz = new Vector2(x * spacing, z * spacing);
                if (xz.sqrMagnitude > poolRadius * poolRadius) continue;
                poured.Add(new Vector4(xz.x, radius, xz.y, 1f));
                poured.Add(new Vector4(xz.x, radius + spacing, xz.y, 1f));
                poured.Add(new Vector4(xz.x, StickCheckHeight - radius + 0.1f, xz.y, 1f));
            }
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(poured.ToArray(), poured.Count) && fluid.CapturePouredWax(),
                "26 液体の押印試験を準備できません。");
            fluid.Reset();
            fluid.Step(true, StickCheckHeight + spacing, 0f);
            fluid.Step(true, StickCheckHeight, 0f);
            fluid.ReadThermalSummary(true);
            Require(fluid.SolidCount == 0 && fluid.HeadContactCount > 0, "26 液体の接触層ができていません。");
        }

        private static Vector4[] FreezeContactAndDeepWax(WaxFluidSimulation fluid, Vector4[] positions)
        {
            var thermal = new Vector4[positions.Length];
            fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
            for (int i = 0; i < positions.Length; i++)
            {
                // Keep one spacing of liquid immediately below the solid contact layer.
                float gap = StickCheckHeadGap(positions[i], 0f, fluid.GrooveWidth);
                if (Mathf.Abs(gap) < StickCheckRange || (float.IsFinite(gap) && gap >= StickCheckRange + WaxFluidSimulation.Spacing))
                {
                    thermal[i].x = WaxThermalModel.AmbientTemperature;
                    thermal[i].z = 1f;
                }
            }
            fluid.ThermalState.SetData(thermal);
            fluid.ReadThermalSummary(true);
            Require(fluid.HeadContactSolidFraction == 1f && fluid.SolidFraction < fluid.HeadReleaseSolidFraction,
                "26 接触層が固化し、離型には早い試験状態を作れません。");
            return thermal;
        }

        // Signed gap at the horizontal test pose, matching the contact band used by Predict and readback.
        private static float StickCheckHeadGap(Vector4 position, float offset, float width)
        {
            const float radius = WaxFluidSimulation.StampRadius;
            float x = position.x - offset;
            if (x * x + position.z * position.z >= radius * radius) return float.PositiveInfinity;
            float recess = Mathf.Abs(x) < width * 0.5f ? WaxFluidSimulation.GrooveDepth : 0f;
            return StickCheckHeight - WaxFluidSimulation.ParticleRadius + recess - position.y;
        }

        private static void CheckStickFollowsHead(Vector4[] before, Vector4[] after, Vector4[] thermal, float width)
        {
            int followed = 0, fixedDeep = 0;
            for (int i = 0; i < before.Length; i++)
            {
                if (thermal[i].z <= 0.5f) continue;
                float startGap = StickCheckHeadGap(before[i], 0f, width);
                float shiftedGap = StickCheckHeadGap(before[i], StickCheckShift, width);
                // Check particles that stay in contact when the footprint is evaluated at the new offset.
                if (Mathf.Abs(startGap) < StickCheckRange && Mathf.Abs(shiftedGap) < StickCheckRange)
                {
                    float dx = after[i].x - before[i].x;
                    Require(Mathf.Abs(dx - StickCheckShift) <= 0.001f && after[i].y == before[i].y && after[i].z == before[i].z,
                        $"26 接触層の固化粒子 {i} がヘッドに追従しません。X変位 {dx:F4}mm。");
                    followed++;
                }
                else if (startGap >= StickCheckRange && float.IsFinite(startGap) && shiftedGap >= StickCheckRange)
                {
                    Same(before[i], after[i], $"26 接触層より深い固化粒子 {i} が移動しました。");
                    fixedDeep++;
                }
            }
            Require(followed > 0 && fixedDeep > 0, "26 追従層または深い固化層を測定できません。");
            Debug.Log($"[26] +{StickCheckShift:F1}mm に追従 {followed}粒／深部で固定 {fixedDeep}粒。");
        }

        private static void CheckLiquidDrag(Vector4[] before, Vector4[] after, Vector4[] thermal, float width)
        {
            float total = 0f;
            int count = 0;
            for (int i = 0; i < before.Length; i++)
            {
                float gap = StickCheckHeadGap(before[i], 0f, width);
                if (thermal[i].z > 0.5f || gap < StickCheckRange || gap >= StickCheckRange + WaxFluidSimulation.Spacing) continue;
                total += after[i].x - before[i].x;
                count++;
            }
            Require(count > 0 && float.IsFinite(total), "26 接触層直下の液体のX変位を測定できません。");
            Debug.Log($"[26] 接触層直下の液体 {count}粒の平均X変位 {total / count:+0.0000;-0.0000;0.0000}mm。");
        }

        private static void CheckRimBias(Vector4[] before, Vector4[] after)
        {
            const int directions = 16;
            int Sector(Vector4 position) => (Mathf.RoundToInt(Mathf.Atan2(position.z, position.x) * directions / (2f * Mathf.PI))
                + directions) % directions;

            float[] RimHeights(Vector4[] positions)
            {
                var radius = new float[directions];
                var heights = new float[directions];
                System.Array.Fill(heights, float.NegativeInfinity);
                foreach (Vector4 position in positions)
                {
                    int sector = Sector(position);
                    radius[sector] = Mathf.Max(radius[sector], new Vector2(position.x, position.z).magnitude);
                }
                foreach (Vector4 position in positions)
                {
                    int sector = Sector(position);
                    if (new Vector2(position.x, position.z).magnitude < radius[sector] - 2f * WaxFluidSimulation.Spacing) continue;
                    heights[sector] = Mathf.Max(heights[sector], position.y + WaxFluidSimulation.ParticleRadius);
                }
                return heights;
            }

            float[] start = RimHeights(before);
            float[] shifted = RimHeights(after);
            const int rear = directions / 2;
            Debug.Log($"[26] ふちの頂部（移動前→移動後）進行側 {start[0]:F3}→{shifted[0]:F3}mm／"
                + $"後退側 {start[rear]:F3}→{shifted[rear]:F3}mm／移動後の差 {shifted[0] - shifted[rear]:F3}mm。");
        }

        private static void CheckLockAtFullSolidification(WaxFluidSimulation fluid)
        {
            fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.AmbientTemperature);
            fluid.ReadThermalSummary(true);
            Require(fluid.CanReleaseHead, "26 横移動ロックの試験で離型条件に到達しません。");

            var host = new GameObject("26 固化層のヘッドへのくっつき") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            try
            {
                var demo = host.AddComponent<WaxFluidDemo>();
                demo.fluid = fluid;
                demo.pressed = true;
                demo.stampOffset = StickCheckShift;
                demo.AdjustStampOffset(0.25f);
                Require(demo.stampOffset == StickCheckShift, "26 離型可能なヘッドがさらに横へ動きました。");
                demo.AdjustStampOffset(-StickCheckShift);
                Require(demo.stampOffset == StickCheckShift, "26 離型可能なヘッドが押印開始位置へ戻りました。");
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        private static void CheckReleaseUnaffected() => WaxHeadReleaseChecks.Run();
    }
}
#endif
