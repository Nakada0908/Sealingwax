#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxThinSheetChecks
    {
        private const int Size = 256;
        private const float HalfSize = 11f;
        private const float RaisedHeight = WaxFluidDemo.RaisedStampHeight;

        [MenuItem("シーリングワックス/検証/過去の検証/09-5 ペラペラとエンボスヒーター")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat),
                "検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            WaxThinSheetStock stock = CheckStock(fluid);
            LoadRedBase(fluid);
            Require(stock.TryTake(WaxParticleColor.GoldIndex) && stock.Count == WaxThinSheetStock.Capacity - 1
                && stock.CountOf(WaxParticleColor.GoldIndex) == WaxThinSheetStock.DefaultBeads - 2,
                "在庫の金のペラペラを1枚使えません。");
            var sheet = new WaxThinSheetPlacement(WaxParticleColor.GoldIndex, fluid.ReadPouredMidpointX(),
                WaxThinSheetPlacement.DefaultThickness, WaxThinSheetPlacement.DefaultHeatingSeconds);
            CheckRenderAndPress(fluid, sheet);
            Debug.Log("09-5 赤い下地の右半分に厚みと直線の境目を持つ金の膜が残り、下地の粒子色は赤を保持。"
                + "片面照射から押印、ビーズ数−1枚、スプーン残りと剥がした蝋の混合、10枚上限を確認しました。");
        }

        private static WaxThinSheetStock CheckStock(WaxFluidSimulation fluid)
        {
            var stock = new WaxThinSheetStock();
            const int beads = WaxThinSheetStock.DefaultBeads;
            Require(!stock.TryMake(WaxParticleColor.GoldIndex, 0) && !stock.TryTake(WaxParticleColor.GoldIndex),
                "空の在庫から取り出せるか、ビーズなしで作れます。");
            Require(stock.TryMake(WaxParticleColor.GoldIndex, beads) && stock.Count == beads - 1
                && stock.CountOf(WaxParticleColor.GoldIndex) == beads - 1
                && stock.BatchResidueGrams == WaxBeadMelting.GramsPerBead && stock.MixedGrams == stock.BatchResidueGrams
                && stock.MixedColorUnits == WaxParticleColor.GoldUnits, "ビーズ数−1枚、またはスプーンに残る1粒分が一致しません。");
            Require(stock.TryMake(WaxParticleColor.RedIndex, 6) && stock.Count == 9
                && !stock.TryMake(WaxParticleColor.RedIndex, 3) && stock.Count == 9
                && stock.TryMake(WaxParticleColor.RedIndex, 2) && stock.Count == WaxThinSheetStock.Capacity
                && !stock.TryMake(WaxParticleColor.GoldIndex, 2) && stock.Count == WaxThinSheetStock.Capacity
                && stock.BatchResidueGrams == 3m * WaxBeadMelting.GramsPerBead
                && stock.MixedColorUnits == new Vector3Int(
                    (int)decimal.Round((WaxParticleColor.GoldUnits.x + 2m * WaxParticleColor.RedUnits.x) / 3m),
                    (int)decimal.Round((WaxParticleColor.GoldUnits.y + 2m * WaxParticleColor.RedUnits.y) / 3m),
                    (int)decimal.Round((WaxParticleColor.GoldUnits.z + 2m * WaxParticleColor.RedUnits.z) / 3m)),
                "10枚上限、または入らない仕込みで在庫を維持する処理に失敗しました。");

            // A real spoon peel contributes its measured mass and color, even when sheet stock is full.
            var inSpoon = new[] { new Vector4(-2f, 4f, 0f, 0f), new Vector4(2f, 4f, 0f, 0f) };
            var poured = new[] { new Vector4(4f, WaxFluidSimulation.ParticleRadius, 0f, 1f) };
            var colors = new[] { WaxParticleColor.RedUnits, WaxParticleColor.GoldUnits };
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(inSpoon, 2, colors) && !fluid.TryCaptureSpoonPeel(out _, out _),
                "液体の蝋をスプーンからはがせます。");
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(inSpoon, 2, colors, WaxThermalModel.AmbientTemperature)
                && fluid.TryAppendParticles(poured, 1, new[] { WaxParticleColor.RedUnits }), "スプーン残りを準備できません。");
            WaxColorTotals expectedPeel = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits) + WaxParticleColor.GoldUnits;
            Require(fluid.TryCaptureSpoonPeel(out int portions, out WaxColorTotals colorUnits) && portions == 2
                && colorUnits == expectedPeel, "はがした蝋の色か量に注いだ蝋が混ざっています。");
            stock.AddSpoonPeel(portions, colorUnits);
            fluid.Reset();
            int totalPortions = 3 * WaxBeadMelting.ParticlesPerBead + 2;
            int redPortions = 2 * WaxBeadMelting.ParticlesPerBead + 1;
            int goldPortions = WaxBeadMelting.ParticlesPerBead + 1;
            var expectedMixed = new Vector3Int(
                (int)decimal.Round(((decimal)redPortions * WaxParticleColor.RedUnits.x + (decimal)goldPortions * WaxParticleColor.GoldUnits.x) / totalPortions),
                (int)decimal.Round(((decimal)redPortions * WaxParticleColor.RedUnits.y + (decimal)goldPortions * WaxParticleColor.GoldUnits.y) / totalPortions),
                (int)decimal.Round(((decimal)redPortions * WaxParticleColor.RedUnits.z + (decimal)goldPortions * WaxParticleColor.GoldUnits.z) / totalPortions));
            Require(stock.Count == WaxThinSheetStock.Capacity
                && stock.MixedGrams == stock.BatchResidueGrams + 2 * WaxBeadMelting.GramsPerParticle
                && stock.MixedColorUnits == expectedMixed,
                "スプーンからはがした蝋が混合ストックに入りません。");
            SameAll(poured, Positions(fluid), "はがすと注いだ蝋まで消えるか、スプーン残りが下地に入ります。");
            return stock;
        }

        private static void LoadRedBase(WaxFluidSimulation fluid)
        {
            const int radius = 11;
            const float spacing = WaxFluidSimulation.Spacing;
            var positions = new List<Vector4>();
            for (int z = -radius; z <= radius; z++)
            for (int x = -radius; x <= radius; x++)
            {
                if (x * x + z * z > radius * radius) continue;
                for (int y = 0; y < 5; y++)
                    positions.Add(new Vector4(x * spacing, WaxFluidSimulation.ParticleRadius + y * spacing, z * spacing, 1f));
            }
            var colors = new Vector3Int[positions.Count];
            Array.Fill(colors, WaxParticleColor.RedUnits);
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors, WaxThermalModel.AmbientTemperature)
                && fluid.CapturePouredWax(), "注いだ赤い下地を準備できません。");
            fluid.Reset();
        }

        private static void CheckRenderAndPress(WaxFluidSimulation fluid, WaxThinSheetPlacement sheet)
        {
            var cameraObject = new GameObject("ペラペラ検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = HalfSize;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.transform.SetPositionAndRotation(Vector3.up * 30f, Quaternion.Euler(90f, 0f, 0f));
                camera.GetUniversalAdditionalCameraData();

                using var renderer = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(renderer.Error == null, renderer.Error);
                renderer.EnableDepthCapture();
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の検証カメラを描画できません。");

                CheckLayer(sheet, Capture(null), Capture(sheet));
                HeatAndPress(fluid, sheet);
                CheckLayer(sheet, Capture(null), Capture(sheet));

                (Vector4[] Color, Vector2[] Depth) Capture(WaxThinSheetPlacement placed)
                {
                    renderer.ThinSheet = placed;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    return (ReadPixels<Vector4>(target), ReadPixels<Vector2>(renderer.CapturedDepth));
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static T[] ReadPixels<T>(RenderTexture texture) where T : struct
        {
            Require(texture != null && texture.width == Size && texture.height == Size, "検証用の描画先が見つかりません。");
            var request = AsyncGPUReadback.Request(texture);
            request.WaitForCompletion();
            Require(!request.hasError, "ペラペラの検証画像を GPU から読み取れません。");
            return request.GetData<T>().ToArray();
        }

        private static void HeatAndPress(WaxFluidSimulation fluid, WaxThinSheetPlacement sheet)
        {
            Vector4[] before = Positions(fluid);
            Require(!sheet.ReadyToPress && sheet.TryStartHeating(fluid) && !sheet.TryStartHeating(fluid),
                "ペラペラの照射を開始できません。");
            int steps = Mathf.CeilToInt(sheet.HeatingSeconds / WaxFluidSimulation.StepSeconds);
            for (int i = 0; i < steps; i++)
            {
                Require(sheet.IsHeating && !sheet.ReadyToPress, "指定より早く照射が終わりました。");
                fluid.Step(false, RaisedHeight, 0f);
                sheet.AdvanceHeating(fluid);
            }
            Require(sheet.ReadyToPress && !sheet.IsHeating, "照射から押印へ移れません。");
            var thermal = new Vector4[fluid.Count];
            fluid.ThermalState.GetData(thermal, 0, 0, thermal.Length);
            int warmed = 0, cool = 0, hottest = 0;
            for (int i = 0; i < thermal.Length; i++)
            {
                if (before[i].x < sheet.SplitX)
                {
                    Require(thermal[i].x < fluid.SolidificationTemperature && thermal[i].z > 0.5f,
                        "膜が載っていない側まで加熱しました。");
                    cool++;
                }
                else if (thermal[i].x >= fluid.RemeltingTemperature)
                {
                    warmed++;
                    if (thermal[i].x > thermal[hottest].x) hottest = i;
                }
            }
            Require(warmed > 100 && cool > 100 && thermal[hottest].x <= fluid.TemperatureLimit,
                "金の膜側の蝋を上限内で温められません。");

            fluid.Step(false, RaisedHeight, 0f);
            var after = new Vector4[1];
            fluid.ThermalState.GetData(after, 0, hottest, 1);
            Require(after[0].x < thermal[hottest].x, "照射が止まっていません。");

            float height = RaisedHeight;
            const float gap = WaxFluidSimulation.ReferencePressGap;
            while (height > gap)
            {
                height = Mathf.MoveTowards(height, gap, 22f * WaxFluidSimulation.StepSeconds);
                fluid.Step(true, height, 0f);
            }
            // A gold region visible above unchanged red particles cannot come from mixed ribbons.
            Require(fluid.Count == before.Length && fluid.ReadColorTotals() == WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, before.Length),
                "金の膜を押すと下地の赤の粒子数か色が変わりました。");
        }

        private static void CheckLayer(WaxThinSheetPlacement sheet, (Vector4[] Color, Vector2[] Depth) bare,
            (Vector4[] Color, Vector2[] Depth) layered)
        {
            const float pixelSize = 2f * HalfSize / Size;
            int gold = 0, red = 0, goldAtEdge = 0, redAtEdge = 0;
            for (int z = 0; z < Size; z++)
            for (int x = 0; x < Size; x++)
            {
                int index = z * Size + x;
                float worldX = (x + 0.5f) * pixelSize - HalfSize;
                float absZ = Mathf.Abs((z + 0.5f) * pixelSize - HalfSize);
                float fromEdge = worldX - sheet.SplitX;
                bool hasWax = bare.Depth[index].x > 0f;
                float lift = bare.Depth[index].x - layered.Depth[index].x;
                Vector3 delta = layered.Color[index] - bare.Color[index];
                if (!hasWax || fromEdge < 0f)
                {
                    Require(Mathf.Abs(lift) < 0.001f && delta.sqrMagnitude < 0.000009f,
                        "膜が左半分または蝋のない箇所に付きました。");
                    if (hasWax && absZ < 2f && fromEdge > -4f && bare.Color[index].x > bare.Color[index].y + 0.025f)
                    {
                        red++;
                        if (fromEdge > -0.25f) redAtEdge++;
                    }
                }
                else if (absZ < 2f && fromEdge < 4f && lift > sheet.Thickness * 0.75f
                    && Mathf.Abs(lift - sheet.Thickness) < 0.06f && delta.y > 0.05f)
                {
                    gold++;
                    if (fromEdge < 0.25f) goldAtEdge++;
                }
            }
            Require(gold > 600 && red > 600 && goldAtEdge > 25 && redAtEdge > 25,
                $"独立した金の膜と直線の境目が見えません。金 {gold}／赤 {red}／境目の金 {goldAtEdge}／境目の赤 {redAtEdge}");
        }
    }
}
#endif
