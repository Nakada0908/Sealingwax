#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        internal static IEnumerable<object> RunMouldPlateChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("型プレートの対応と表示", 0f) == true) yield break;
            var shapes = new[] { "octagon", "sphere", "heart", "star", "sunflower", "duck", "paw" };
            var files = WaxMouldPlateDisplay.Files;
            Require(files.Count == shapes.Length && WaxShopCatalog.AllMoulds.Count == shapes.Length,
                "379 型とプレートはそれぞれ7種必要です。");
            for (int i = 0; i < shapes.Length; i++)
            {
                string shape = shapes[i];
                string expected = $"wax_mold_{shape}_{513 + i}.glb";
                Require(WaxShopCatalog.FindMould(shape) != null && files.TryGetValue(shape, out string file)
                    && file == expected && File.Exists(Path.Combine(Application.streamingAssetsPath, "WorkshopProps", file)),
                    $"379 {shape} のプレート定義またはGLBが不正です。");
            }
            onJudgmentLine?.Invoke("PASS 379 全7形とプレート513〜519の一対一対応");

            Require(SystemInfo.supportsComputeShaders, "379 には Compute Shader が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "379 流体または作業台のシェーダーが見つかりません。");
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                foreach (var demo in InventoryCheckDemo("379 型プレート", shader, lit))
                {
                    demo.LoadProductState(save);
                    demo.meltingMode = true;
                    demo.fluid.ResetMelting();
                    using var stage = new WaxWorkbenchStage(null, lit, demo.activeLayout);
                    demo.workbenchStage = stage;
                    var display = stage.MouldPlate;
                    Require(!demo.TryBeginMouldCast("duck") && demo.productState.CastSession == null,
                        "379 未購入のアヒル型で鋳造できました。");
                    demo.productState.OwnedMouldIds.UnionWith(shapes);
                    for (int i = 0; i < shapes.Length; i++)
                    {
                        string shape = shapes[i];
                        if (reportProgress?.Invoke($"型プレート {shape}", i / (float)shapes.Length) == true)
                            yield break;
                        var previous = display.VisiblePlate;
                        demo.SelectMould(shape);
                        while (!display.Loading.IsCompleted) yield return null;
                        var plate = display.VisiblePlate;
                        Require(plate != null && plate.activeInHierarchy && plate.name == files[shape]
                            && plate.GetComponentInChildren<MeshRenderer>() != null
                            && (previous == null || !previous.activeSelf),
                            $"379 {shape} の選択とプレート表示が一致しません。");
                    }

                    demo.SelectMould("star");
                    var pending = display.Loading;
                    // 選択中の形とセッションの形を意図的に変え、古い読み込みの完了も待つ。
                    Require(demo.TryBeginMouldCast("duck"), "379 アヒル型のセットに失敗しました。");
                    while (!pending.IsCompleted || !display.Loading.IsCompleted) yield return null;
                    Require(display.VisiblePlate != null && display.VisiblePlate.name == files["duck"],
                        "379 鋳造中の形が選択中の形より優先されません。");
                    demo.LoadProductState(save);
                    while (!display.Loading.IsCompleted) yield return null;
                    Require(stage.DisplayedMouldCavityId == "duck" && display.VisiblePlate != null
                        && display.VisiblePlate.name == files["duck"],
                        "379 鋳造セッションの復元後にアヒル型が表示されません。");
                    demo.demoCamera.aspect = 1f;
                    var bounds = display.VisiblePlate.GetComponentInChildren<MeshRenderer>().bounds;
                    foreach (bool topView in new[] { true, false })
                    {
                        demo.topView = topView;
                        demo.PositionCamera();
                        var planes = GeometryUtility.CalculateFrustumPlanes(demo.demoCamera);
                        Require(GeometryUtility.TestPlanesAABB(planes, new Bounds(stage.ActiveMouldCenter, Vector3.zero)),
                            "379 空洞が画面に収まりません。");
                        foreach (var plane in planes)
                        {
                            Vector3 normal = plane.normal;
                            float radius = Vector3.Dot(bounds.extents,
                                new Vector3(Mathf.Abs(normal.x), Mathf.Abs(normal.y), Mathf.Abs(normal.z)));
                            Require(plane.GetDistanceToPoint(bounds.center) >= radius,
                                "379 プレートが画面に収まりません。");
                        }
                    }
                    Require(demo.CancelMouldCastIfActive(), "379 鋳造を取り消せません。");
                    while (!display.Loading.IsCompleted) yield return null;
                    Require(stage.DisplayedMouldCavityId == null && display.VisiblePlate != null
                        && display.VisiblePlate.name == files[WaxShopCatalog.ShapeId],
                        "379 取消後に選択中の型へ戻りません。");
                }
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            onJudgmentLine?.Invoke("PASS 379 形選択・表示切替・未購入の拒否・鋳造セッション復元と取消");
        }
    }
}
#endif
