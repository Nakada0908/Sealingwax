#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using GLTFast;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunBeadModelChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("粒マスターの形と表示", 0f) == true) yield break;
            var shapes = new[] { "octagon", "sphere", "heart", "star", "sunflower", "duck", "paw" };
            var files = WaxBeadModels.Files;
            Require(files.Count == shapes.Length && WaxShopCatalog.AllMoulds.Count == shapes.Length,
                "381 型と粒マスターはそれぞれ7種必要です。");
            for (int i = 0; i < shapes.Length; i++)
            {
                string shape = shapes[i];
                string expected = $"wax_grain_{shape}_{506 + i}.glb";
                Require(WaxShopCatalog.FindMould(shape) != null && files.TryGetValue(shape, out string file)
                    && file == expected && File.Exists(Path.Combine(Application.streamingAssetsPath, "WorkshopProps", file)),
                    $"381 {shape} の粒マスター定義またはGLBが不正です。");
            }
            onJudgmentLine?.Invoke("PASS 381 全7形と粒マスター506〜512の一対一対応");

            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(lit != null, "381 粒のシェーダーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            var melting = new WaxBeadMelting(fluid.PortionsPerBead);
            // 同形の2粒にも異なるロット色を割り当てる。
            var lots = new WaxLot[shapes.Length + 1];
            for (int i = 0; i < lots.Length; i++)
            {
                var totals = WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(i), WaxBeadMelting.ParticlesPerBead);
                var lot = new WaxLot(i + 1, shapes[i % shapes.Length], WaxBeadMelting.GramsPerBead, totals,
                    WaxKind.Tenacious, WaxGlitterKind.None, 0, false);
                lots[i] = lot;
                Require(melting.TryAddLot(lot, 1, WaxKind.Tenacious, () => new[] { lot }),
                    $"381 {lot.ShapeId} の投入に失敗しました。");
            }

            var host = new GameObject("381 粒マスター検証", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                var camera = host.GetComponent<Camera>();
                camera.enabled = false;
                using var stage = new WaxMeltingStage(host.transform, lit, fluid);
                using var overlay = new WaxSpoonLoadingOverlay(host.transform, lit);
                stage.Update(true, melting);
                overlay.ShowAndSync(camera, WaxSpoonModelCatalog.Default, stage, melting);
                var loading = stage.BeadModels.Loading;
                while (!loading.IsCompleted) yield return null;
                stage.Update(true, melting);
                overlay.ShowAndSync(camera, WaxSpoonModelCatalog.Default, stage, melting);
                Require(overlay.DisplayedBeadCount == lots.Length, "381 拡大表示の粒数が不一致です。");
                var properties = new MaterialPropertyBlock();
                for (int i = 0; i < lots.Length; i++)
                {
                    string shape = lots[i].ShapeId;
                    Mesh master = stage.BeadModels.Get(shape).Mesh;
                    Require(master != null && master == stage.BeadMesh(i) && master == overlay.DisplayedBeadMesh(i)
                        && overlay.DisplayedBeadShapeId(i) == shape, $"381 {shape} の粒マスターが表示されていません。");
                    Bounds bounds = master.bounds;
                    Require(bounds.center.magnitude < 0.0001f && Mathf.Abs(bounds.size.y - 1f) < 0.0001f
                        && Mathf.Abs(Mathf.Max(bounds.size.x, bounds.size.z) - 1f) < 0.0001f,
                        $"381 {shape} の表示寸法が不正です。");
                    Transform bead = overlay.DisplayedBeadTransform(i);
                    bead.GetComponent<MeshRenderer>().GetPropertyBlock(properties);
                    Require(Vector4.Distance(properties.GetVector("_BaseColor"), lots[i].MeanColor) < 0.001f,
                        $"381 {shape} の粒色がロット {lots[i].LotId} と一致しません。");
                    float gap = float.PositiveInfinity;
                    foreach (Vector3 vertex in master.vertices)
                    {
                        Vector3 point = bead.localPosition + bead.localRotation * Vector3.Scale(vertex, bead.localScale);
                        gap = Mathf.Min(gap, point.y - WaxMeltingStage.Floor(point.x, point.z));
                    }
                    Require(Mathf.Abs(gap - 0.04f) < 0.001f, $"381 {shape} の着座間隔が不正です（{gap} mm）。");
                }
                onJudgmentLine?.Invoke("PASS 381 実スプーンと拡大表示の粒マスター・単位寸法・着座・ロット色");

                if (reportProgress?.Invoke("粒マスターの読み込み失敗", 0.5f) == true) yield break;
                var failure = new TaskCompletionSource<GltfImport>();
                using var fallbackStage = new WaxMeltingStage(host.transform, lit, fluid, new WaxBeadModels(_ => failure.Task));
                fallbackStage.Update(true, melting);
                Mesh generated = fallbackStage.BeadMesh(0);
                failure.SetResult(null);
                var failedLoads = fallbackStage.BeadModels.Loading;
                while (!failedLoads.IsCompleted) yield return null;
                fallbackStage.Update(true, melting);
                overlay.ShowAndSync(camera, WaxSpoonModelCatalog.Default, fallbackStage, melting);
                Require(generated != null && generated.name == shapes[0]
                    && generated.vertexCount == 6 * WaxBeadShapeMeshes.Outlines[shapes[0]].Length
                    && generated == fallbackStage.BeadMesh(0) && generated == overlay.DisplayedBeadMesh(0),
                    "381 読み込み失敗時に生成メッシュが表示されません。");
                onJudgmentLine?.Invoke("PASS 381 読み込み中と失敗時に生成メッシュを表示");
            }
            finally
            {
                UnityEngine.Rendering.CoreUtils.Destroy(host);
            }
        }
    }
}
#endif
