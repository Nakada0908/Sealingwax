#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxGlitterChecks
    {
        [MenuItem("シーリングワックス/検証/過去の検証/09/09-1 ラメの投入と保存")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders, "検証には Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            CheckBatchDoses(fluid);
            CheckStirringAndSolidification(fluid);
            Debug.Log("09-1 ラメの投入量、撹拌、押印への引き継ぎと固化後の保持を確認しました。");
        }

        private static void CheckBatchDoses(WaxFluidSimulation fluid)
        {
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "スプーンのシェーダーが見つかりません。");
            using var stage = new WaxMeltingStage(null, lit, fluid);
            var batch = new WaxBeadMelting();
            var blend = new WaxGlitterBlend(WaxGlitterKind.Gold, 1f);
            foreach (WaxGlitterKind added in Enum.GetValues(typeof(WaxGlitterKind)))
            {
                batch.Reset();
                fluid.ResetMelting();
                Require(batch.AddBatch(blend, added, WaxGlitter.DefaultAddedGrams)
                    && !batch.AddBatch(blend, added, WaxGlitter.DefaultAddedGrams), "仕込みに1回だけ投入できません。");

                const int firstMelt = 37;
                for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                {
                    Require(stage.Emit(bead, 0, firstMelt, 80f, batch), "融解途中の生成に失敗しました。");
                }
                var builtIn = new Vector3Int(15_000_000, 0, 0); // 1.5 g の 1%。
                Vector3Int addedDose = WaxGlitter.Units(added, 0.015f);
                Vector3Int partial = Sum(ReadGlitter(fluid));
                const int meltedBuiltIn = 3_000 * firstMelt * WaxBeadMelting.BeadsPerBatch;
                Vector3Int dissolvedDose = WaxGlitter.Units(added, 0.015f * firstMelt / 200);
                Require(partial == new Vector3Int(meltedBuiltIn, 0, 0) + dissolvedDose,
                    "融解途中のラメ量が一致しません。");

                for (int bead = 0; bead < WaxBeadMelting.BeadsPerBatch; bead++)
                {
                    Require(stage.Emit(bead, firstMelt, WaxBeadMelting.ParticlesPerBead - firstMelt, 80f, batch),
                        "残りの融解粒子の生成に失敗しました。");
                }
                Require(Sum(ReadGlitter(fluid)) == builtIn + addedDose, "融解後のラメ量が仕込み量と一致しません。");
            }
        }

        private static void CheckStirringAndSolidification(WaxFluidSimulation fluid)
        {
            fluid.ResetMelting();
            fluid.SetGlitterExchange(0f, WaxGlitter.DefaultStirringExchange);
            const float x = 8f;
            float y = WaxFluidSimulation.SpoonBaseHeight + WaxFluidSimulation.SpoonCurvature * x * x
                + WaxFluidSimulation.ParticleRadius * 1.1f;
            var points = new[] { new Vector4(x, y, 0f, 0f),
                new Vector4(x, y + WaxFluidSimulation.Spacing, 0f, 0f) };
            var input = new[] { new Vector3Int(15_000, 0, 3_000), new Vector3Int(0, 10_000, 0) };
            Require(fluid.TryAppendParticles(points, points.Length, glitter: input), "撹拌試験の粒子を生成できません。");
            fluid.Step(false, 28f, 0f);
            Require(ReadGlitter(fluid)[0] == input[0], "撹拌なし・拡散ゼロでも配合が変わりました。");
            for (int i = 0; i < 8; i++)
            {
                fluid.SetStirrer(true, Positions(fluid)[0], Vector3.forward * 24f);
                fluid.Step(false, 28f, 0f);
            }
            Vector3Int[] mixed = ReadGlitter(fluid);
            Require(mixed[1].x > 0 && mixed[0].y > 0 && mixed[1].z > 0 && Sum(mixed) == Sum(input),
                "撹拌で種類別の総量を保存したままラメを交換できません。");

            // Use poured positions at the base so pressing and natural cooling have a stable starting state.
            fluid.ResetMelting();
            points[0] = new Vector4(5f, WaxFluidSimulation.ParticleRadius, 0f, 1f);
            points[1] = new Vector4(5f, WaxFluidSimulation.ParticleRadius, WaxFluidSimulation.Spacing, 1f);
            Require(fluid.TryAppendParticles(points, points.Length, glitter: mixed) && fluid.CapturePouredWax(),
                "注いだ蝋を取り込めません。");
            fluid.Reset();
            Vector3Int[] captured = ReadGlitter(fluid);
            Require(captured[0] == mixed[0] && captured[1] == mixed[1],
                "押印への引き継ぎで粒子のラメ量が変わりました。");
            fluid.SetGlitterExchange(WaxGlitter.DefaultDiffusion, WaxGlitter.DefaultStirringExchange);
            for (int step = 0; step < 300; step++) fluid.Step(true, 1.8f, 0f);
            fluid.ReadThermalSummary();
            Require(fluid.SolidCount == fluid.Count, "押印した蝋が固まりません。");
            Vector3Int[] solidGlitter = ReadGlitter(fluid);
            Require(Sum(solidGlitter) == Sum(input), "押印・固化でラメの総量が変わりました。");
            Vector4[] solidPositions = Positions(fluid);
            for (int step = 0; step < 60; step++) fluid.Step(false, 28f, 0f);
            SameAll(solidPositions, Positions(fluid), "固化後に粒子が動きました。");
            Vector3Int[] held = ReadGlitter(fluid);
            Require(held[0] == solidGlitter[0] && held[1] == solidGlitter[1], "固化後にラメの分布が変わりました。");
        }

        internal static Vector3Int[] ReadGlitter(WaxFluidSimulation fluid)
        {
            var data = new Vector3Int[fluid.Count];
            fluid.GlitterUnits.GetData(data, 0, 0, data.Length);
            return data;
        }

        internal static Vector3Int Sum(Vector3Int[] data)
        {
            var total = Vector3Int.zero;
            foreach (Vector3Int units in data) total += units;
            return total;
        }
    }

    public static class WaxGlitterReflectionChecks
    {
        private const int ImageSize = 256;
        private const int GridWidth = 13;
        private const int GridLayers = 8;

        [MenuItem("シーリングワックス/検証/過去の検証/09/09-2 ラメの反射と透け")]
        public static void Run()
        {
            Require(SystemInfo.supportsComputeShaders && SystemInfo.supportsAsyncGPUReadback
                && SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat), "検証には Compute Shader と GPU 読み戻しが必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);

            var cameraObject = new GameObject("ラメの反射 検証カメラ", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            var target = new RenderTexture(ImageSize, ImageSize, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            try
            {
                var camera = cameraObject.GetComponent<Camera>();
                camera.enabled = false;
                camera.orthographic = true;
                camera.orthographicSize = 5.5f;
                camera.nearClipPlane = 0.1f;
                camera.farClipPlane = 100f;
                camera.cullingMask = 0;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = Color.black;
                camera.allowMSAA = false;
                camera.targetTexture = target;
                camera.GetUniversalAdditionalCameraData();
                using var renderer = new WaxDensityFieldRenderer(camera, fluid) { Enabled = true };
                Require(renderer.Error == null, renderer.Error);
                CheckRenderedFlakes(fluid, camera, target, renderer);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(cameraObject);
                UnityEngine.Object.DestroyImmediate(target);
            }
            Debug.Log("09-2 金・銀・オーロラの反射、混在と蝋の内部のラメを確認しました。");
        }

        private static void CheckRenderedFlakes(WaxFluidSimulation fluid, Camera camera, RenderTexture target,
            WaxDensityFieldRenderer renderer)
        {
            // Flat, stationary wax: compare the same central area away from the sides of the slab.
            var positions = new Vector4[GridWidth * GridWidth * GridLayers];
            var amounts = new Vector3Int[positions.Length];
            int index = 0;
            for (int y = 0; y < GridLayers; y++)
            for (int z = 0; z < GridWidth; z++)
            for (int x = 0; x < GridWidth; x++)
            {
                int middle = GridWidth / 2;
                positions[index++] = new Vector4(x - middle, y, z - middle, 0f) * WaxFluidSimulation.Spacing;
            }

            LoadSlab();
            Vector3[] frontBase = Capture(0f);
            Vector3[] tiltedBase = Capture(50f);
            Require(frontBase[frontBase.Length / 2].sqrMagnitude > 0.01f, "蝋の密度場が描画されません。");
            foreach (WaxGlitterKind kind in new[] { WaxGlitterKind.Gold, WaxGlitterKind.Silver, WaxGlitterKind.Aurora })
            {
                Array.Fill(amounts, WaxGlitter.Units(kind, 0.01f * (float)WaxBeadMelting.GramsPerParticle));
                LoadSlab();
                Vector3[] front = Capture(0f, frontBase);
                Vector3[] tilted = Capture(50f, tiltedBase);
                var face = Summarize(front);
                var oblique = Summarize(tilted);
                int changed = 0;
                for (int i = 0; i < front.Length; i++)
                {
                    if ((front[i] - tilted[i]).sqrMagnitude > 0.0001f) changed++;
                }
                Require(face.lit > 20 && oblique.lit > 20 && changed > 20, $"{kind} の反射が視点の移動で変化しません。");
                if (kind == WaxGlitterKind.Gold)
                    Require(face.warm > 20 && oblique.warm > 20, "金ラメの反射が黄色になりません。");
                if (kind == WaxGlitterKind.Silver)
                    Require(face.cool > 20 && oblique.cool > 20, "銀ラメの反射が青白くなりません。");
                if (kind == WaxGlitterKind.Aurora)
                    Require(face.color.y > oblique.color.y + 0.10f && oblique.color.x > face.color.x + 0.10f,
                        "オーロラの反射色が視角で変わりません。");
            }

            var batch = new WaxBeadMelting();
            Require(batch.AddBatch(new WaxGlitterBlend(WaxGlitterKind.Gold, 1f), WaxGlitterKind.Silver, WaxGlitter.DefaultAddedGrams),
                "金ラメ入りの蝋に銀ラメを追加できません。");
            for (int i = 0; i < amounts.Length; i++)
            {
                amounts[i] = batch.GlitterForPortion(i % WaxBeadMelting.BeadsPerBatch, i * 37 % WaxBeadMelting.ParticlesPerBead);
            }
            LoadSlab();
            var mixed = Summarize(Capture(0f, frontBase));
            Require(mixed.warm > 20 && mixed.cool > 20, "同じ蝋に含まれる金ラメと追加の銀ラメが同時に見えません。");

            // Leave three clean particle layers over the glitter. The same top-view rays must
            // only see the buried silver when interior transmission is enabled.
            Vector3Int silver = WaxGlitter.Units(WaxGlitterKind.Silver, 0.04f * (float)WaxBeadMelting.GramsPerParticle);
            for (int i = 0; i < amounts.Length; i++)
                amounts[i] = positions[i].y <= (GridLayers - 4) * WaxFluidSimulation.Spacing ? silver : Vector3Int.zero;
            LoadSlab();
            renderer.GlitterTransmissionDepth = 0f;
            var surfaceOnly = Summarize(Capture(0f, frontBase));
            renderer.GlitterTransmissionDepth = WaxGlitter.DefaultTransmissionDepth;
            var transmitted = Summarize(Capture(0f, frontBase));
            Require(surfaceOnly.lit == 0 && transmitted.cool > 20, "蝋の内部に埋めた銀ラメが表面越しに見えません。");

            void LoadSlab()
            {
                fluid.ResetMelting();
                Require(fluid.TryAppendParticles(positions, positions.Length, glitter: amounts), "描画試験の粒子を生成できません。");
            }

            Vector3[] Capture(float angle, Vector3[] baseline = null)
            {
                Quaternion rotation = Quaternion.Euler(90f - angle, 0f, 0f);
                Vector3 focus = Vector3.up * ((GridLayers - 1) * WaxFluidSimulation.Spacing);
                camera.transform.SetPositionAndRotation(focus - rotation * Vector3.forward * 30f, rotation);
                var request = new UniversalRenderPipeline.SingleCameraRequest { destination = target };
                Require(RenderPipeline.SupportsRenderRequest(camera, request), "URP の検証カメラを描画できません。");
                RenderPipeline.SubmitRenderRequest(camera, request);
                var readback = AsyncGPUReadback.Request(target);
                readback.WaitForCompletion();
                Require(!readback.hasError, "ラメの反射を GPU から読み取れません。");
                var pixels = readback.GetData<Vector4>();
                const int first = ImageSize * 3 / 8;
                const int last = ImageSize * 5 / 8;
                var result = new Vector3[(last - first) * (last - first)];
                int i = 0;
                for (int y = first; y < last; y++)
                for (int x = first; x < last; x++)
                {
                    Vector3 rgb = pixels[y * ImageSize + x];
                    result[i] = baseline == null ? rgb : rgb - baseline[i];
                    i++;
                }
                return result;
            }
        }

        private static (int lit, int warm, int cool, Vector3 color) Summarize(Vector3[] reflections)
        {
            int lit = 0;
            int warm = 0;
            int cool = 0;
            Vector3 total = Vector3.zero;
            foreach (Vector3 rgb in reflections)
            {
                if (Mathf.Max(rgb.x, Mathf.Max(rgb.y, rgb.z)) < 0.008f) continue;
                lit++;
                if (rgb.x > 2f * rgb.z) warm++;
                if (rgb.z > 1.16f * rgb.x) cool++;
                total += rgb;
            }
            return (lit, warm, cool, total / Mathf.Max(1e-5f, total.x + total.y + total.z));
        }
    }
}
#endif
