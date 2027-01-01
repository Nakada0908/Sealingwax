#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxBeadShapeExpansionChecks
    {
        private static readonly (string Id, long ExpectedPrice, bool DefaultOwned)[] ExpectedMoulds =
        {
            ("octagon", 0, true),
            ("sphere", 600, false),
            ("heart", 600, false),
            ("star", 600, false),
            ("sunflower", 800, false),
            ("duck", 800, false),
            ("paw", 600, false),
        };

        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("349 形つき粒の拡充（全7形・形混ぜ溶かし・保存復元）", 0f) == true) yield break;

            CheckCatalogMeshesAndCavities(onJudgmentLine);

            if (reportProgress?.Invoke("349 全7形の型鋳造とセーブ／ロード往復", 0.35f) == true) yield break;
            CheckMouldCastingAndSaveRoundTrip(onJudgmentLine);

            if (reportProgress?.Invoke("349 形混ぜ溶かし（CPU経路）", 0.65f) == true) yield break;
            CheckMixedShapeMeltingCpu(onJudgmentLine);

            if (reportProgress?.Invoke("349 形混ぜ溶かし（表示メッシュ＋GPU経路）", 0.85f) == true) yield break;
            CheckMixedShapeMeltingGpu(onJudgmentLine);
        }

        private static void CheckCatalogMeshesAndCavities(Action<string> onJudgmentLine)
        {
            var allMoulds = WaxShopCatalog.AllMoulds;
            Require(allMoulds.Count == ExpectedMoulds.Length,
                $"349 モールド件数が一致しません（実際={allMoulds.Count}, 期待={ExpectedMoulds.Length}）。");
            Require(WaxBalance.Current.MouldPricePawYen == 600,
                $"349 肉球モールド価格が想定初期値600と一致しません（実際={WaxBalance.Current.MouldPricePawYen}）。");
            Require(WaxShopInspection.FormatShapeId("paw") == "肉球",
                "349 ショップ検査ビューの肉球表示名が一致しません。");

            foreach (var (id, expectedPrice, defaultOwned) in ExpectedMoulds)
            {
                var def = WaxShopCatalog.FindMould(id);
                Require(def != null, $"349 カタログにモールド {id} がありません。");
                Require(def.IsDefaultOwned == defaultOwned,
                    $"349 モールド {id} の初期所持設定が不正です（実際={def.IsDefaultOwned}, 期待={defaultOwned}）。");
                Require(def.PriceYen == expectedPrice,
                    $"349 モールド {id} の価格が一致しません（実際={def.PriceYen}, 期待={expectedPrice}）。");
            }

            Vector2 plateSize = WaxWorkbenchStage.MouldSize;
            var primitive = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            try
            {
                Mesh sphere = primitive.GetComponent<MeshFilter>().sharedMesh;
                using var shapes = new WaxBeadShapeMeshes(sphere);
                Vector3 renderedScale = WaxBeadShapeMeshes.ApplyVisualScale(
                    Vector3.one * WaxMeltingStage.BeadBaseDiameterMm);

                Mesh octagon = shapes.Get(WaxShopCatalog.ShapeId);
                Vector3 refVisualSize = Vector3.Scale(octagon.bounds.size, renderedScale);
                float refWidthMm = Mathf.Max(refVisualSize.x, refVisualSize.z);
                float refThicknessMm = refVisualSize.y;

                foreach (var (id, _, _) in ExpectedMoulds)
                {
                    Mesh mesh = shapes.Get(id);
                    Require(mesh != null && mesh.vertexCount > 0 && mesh.triangles.Length >= 3,
                        $"349 {id} の見た目メッシュが不正です。");
                    Require(id == "sphere" ? mesh == sphere : mesh.name == id,
                        $"349 {id} のメッシュ識別子が一致しません（実際={mesh.name}）。");
                    foreach (Vector3 vertex in mesh.vertices)
                    {
                        Require(!float.IsNaN(vertex.sqrMagnitude) && !float.IsInfinity(vertex.sqrMagnitude),
                            $"349 {id} のメッシュ頂点に無効値があります。");
                    }

                    Vector3 visualSize = Vector3.Scale(mesh.bounds.size, renderedScale);
                    float widthMm = Mathf.Max(visualSize.x, visualSize.z);
                    float thicknessMm = visualSize.y;
                    Require(Mathf.Abs(widthMm - refWidthMm) < 1e-3f
                        && Mathf.Abs(thicknessMm - refThicknessMm) < 1e-3f,
                        $"349 {id} のスケールが全形共通基準と一致しません（幅={widthMm:F3}, 厚み={thicknessMm:F3}）。");

                    WaxMouldCavity cavity = WaxMouldCavity.Create(id);
                    Require(cavity.ShapeId == id, $"349 {id} の空洞IDが一致しません。");
                    Vector2[] slots = cavity.BuildLatticeSlots(WaxFluidSimulation.Spacing, WaxFluidSimulation.ParticleRadius);
                    Require(slots.Length > 0, $"349 {id} の空洞に粒子配置スロットがありません。");

                    if (id == "sphere")
                    {
                        Require(cavity.IsCircle && WaxMouldCavity.DiameterMm <= plateSize.y,
                            "349 sphere の円形空洞がプレートに収まりません。");
                    }
                    else
                    {
                        Require(!cavity.IsCircle && cavity.Vertices.Length == WaxBeadShapeMeshes.Outlines[id].Length,
                            $"349 {id} の空洞輪郭頂点数が一致しません。");
                        float maxSq = WaxMouldCavity.RadiusMm * WaxMouldCavity.RadiusMm + 1e-4f;
                        foreach (Vector2 v in cavity.Vertices)
                        {
                            Require(Mathf.Abs(v.x) <= plateSize.x * 0.5f + 1e-4f
                                && Mathf.Abs(v.y) <= plateSize.y * 0.5f + 1e-4f,
                                $"349 {id} の空洞輪郭が型プレートを超えています。");
                            Require(v.sqrMagnitude <= maxSq,
                                $"349 {id} の空洞頂点が RadiusMm ({WaxMouldCavity.RadiusMm}mm) を超えています。");
                        }
                    }
                }
            }
            finally
            {
                UnityEngine.Rendering.CoreUtils.Destroy(primitive);
            }

            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (lit != null)
            {
                using var stage = new WaxWorkbenchStage(null, lit, WaxLayoutSnapshot.Default, hideMarkerRenderers: false);
                var rimSignatures = new Dictionary<string, (int vertexCount, Vector3 firstVertex, Vector3 midVertex)>();
                foreach (var (id, _, _) in ExpectedMoulds)
                {
                    stage.UpdateMouldCavity(id);
                    Mesh rim = stage.MouldCavityRimMesh;
                    Require(stage.DisplayedMouldCavityId == id && rim != null
                        && rim.vertexCount > 0 && rim.triangles.Length >= 3,
                        $"349 プレート上の {id} 窪み表示メッシュが生成されませんでした。");
                    var verts = rim.vertices;
                    rimSignatures[id] = (verts.Length, verts[0], verts[verts.Length / 2]);
                }

                string[] distinctTargets = { "paw", "octagon", "heart", "sphere" };
                for (int i = 0; i < distinctTargets.Length; i++)
                for (int j = i + 1; j < distinctTargets.Length; j++)
                {
                    var a = rimSignatures[distinctTargets[i]];
                    var b = rimSignatures[distinctTargets[j]];
                    bool differs = a.vertexCount != b.vertexCount
                        || (a.firstVertex - b.firstVertex).sqrMagnitude > 1e-6f
                        || (a.midVertex - b.midVertex).sqrMagnitude > 1e-6f;
                    Require(differs,
                        $"349 プレート上の窪み表示が {distinctTargets[i]} と {distinctTargets[j]} で区別できていません。");
                }
                stage.UpdateMouldCavity(null);
            }

            onJudgmentLine?.Invoke("[349] PASS 全7形状（肉球含む）のカタログ・価格・共通スケール見た目・空洞収容・プレート窪み表示");
        }

        private static void CheckMouldCastingAndSaveRoundTrip(Action<string> onJudgmentLine)
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 10_000 };
                var transactions = new WaxProductTransactions(state, save);
                var ratios = new Dictionary<WaxKind, decimal>
                {
                    [WaxKind.Tenacious] = 0.5m,
                    [WaxKind.GlueGun] = 0.5m,
                };
                const decimal castGrams = 0.6m; // 2粒（1粒 = 0.3g）
                var castColours = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits,
                    WaxWorkshopAdapter.ParticlesForGrams(castGrams));

                long nextLotId = 1;
                foreach (var (id, expectedPrice, defaultOwned) in ExpectedMoulds)
                {
                    if (!defaultOwned)
                    {
                        Require(!WaxMouldCasting.StartCast(state, transactions, state.NextTransactionId++,
                            id, castGrams, castColours, ratios, WaxGlitterKind.None, 0),
                            $"349 未所持の {id} で鋳造が開始できてしまいました。");
                        long beforeMoney = state.MoneyYen;
                        Require(WaxMouldPurchase.TryBuyMould(state, transactions, state.NextTransactionId++, id)
                            && state.MoneyYen == beforeMoney - expectedPrice
                            && state.OwnedMouldIds.Contains(id),
                            $"349 {id} モールドの購入に失敗しました。");
                    }

                    Require(WaxMouldCasting.StartCast(state, transactions, state.NextTransactionId++,
                        id, castGrams, castColours, ratios, WaxGlitterKind.Gold, 42)
                        && state.CastSession != null
                        && state.CastSession.ShapeId == id
                        && state.CastSession.AmountGrams == castGrams
                        && state.CastSession.PieceCount == 2,
                        $"349 {id} の鋳造開始セッションが不正です。");
                    Require(WaxMouldCasting.CompleteCast(state, transactions, state.NextTransactionId++)
                        && state.CastSession == null,
                        $"349 {id} の鋳造完了に失敗しました。");

                    WaxLot lot = state.FindLot(nextLotId++);
                    Require(lot != null && lot.ShapeId == id && lot.AmountGrams == castGrams && !lot.IsReuse
                        && lot.ColourTotals == castColours
                        && lot.GlitterKind == WaxGlitterKind.Gold && lot.GlitterUnits == 42
                        && lot.KindRatios.Count == 2
                        && lot.KindRatios[WaxKind.Tenacious] == 0.5m
                        && lot.KindRatios[WaxKind.GlueGun] == 0.5m,
                        $"349 {id} の鋳造ロット内容が不一致です。");
                }

                // 肉球の流し込み鋳造（BeginPourCast → UpdateCastSession → CompleteCast）も確認。
                var pawPourColours = WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(6),
                    WaxWorkshopAdapter.ParticlesForGrams(WaxBeadMelting.GramsPerBead));
                var pawRatios = new Dictionary<WaxKind, decimal> { [WaxKind.Sunflower] = 1m };
                Require(WaxMouldCasting.BeginPourCast(state, transactions, state.NextTransactionId++, "paw")
                    && WaxMouldCasting.UpdateCastSession(state, transactions, state.NextTransactionId++,
                        WaxBeadMelting.GramsPerBead, pawPourColours, pawRatios, WaxGlitterKind.None, 0)
                    && WaxMouldCasting.CompleteCast(state, transactions, state.NextTransactionId++),
                    "349 肉球の流し込み鋳造フローに失敗しました。");
                WaxLot pawPourLot = state.FindLot(nextLotId);
                Require(pawPourLot != null && pawPourLot.ShapeId == "paw"
                    && pawPourLot.AmountGrams == WaxBeadMelting.GramsPerBead && !pawPourLot.IsReuse
                    && pawPourLot.ColourTotals == pawPourColours,
                    "349 肉球の流し込み鋳造ロットが不正です。");

                string snapshot = WaxProductSave.Snapshot(state);
                WaxProductState reloaded = save.Load();
                Require(WaxProductSave.Snapshot(reloaded) == snapshot,
                    "349 全7形ロットとモールド所持状態のセーブ／ロード往復が一致しません。");
                Require(reloaded.OwnedMouldIds.SetEquals(state.OwnedMouldIds)
                    && reloaded.Lots.Count == state.Lots.Count,
                    "349 ロード後の所持モールドまたはロット件数が不一致です。");
                for (int i = 0; i < state.Lots.Count; i++)
                {
                    WaxLot a = state.Lots[i];
                    WaxLot b = reloaded.Lots[i];
                    Require(a.LotId == b.LotId && a.ShapeId == b.ShapeId && a.AmountGrams == b.AmountGrams
                        && a.ColourTotals == b.ColourTotals && a.GlitterKind == b.GlitterKind
                        && a.GlitterUnits == b.GlitterUnits && a.IsReuse == b.IsReuse
                        && a.KindRatios.Count == b.KindRatios.Count
                        && a.KindRatios.All(pair => b.KindRatios.TryGetValue(pair.Key, out decimal r) && r == pair.Value),
                        $"349 ロード後のロット #{a.LotId} ({a.ShapeId}) が一致しません。");
                }

                onJudgmentLine?.Invoke("[349] PASS 全7形の型鋳造（0.3g換算・肉球の流し込み含む）と形つきロットのセーブ／ロード往復一致");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckMixedShapeMeltingCpu(Action<string> onJudgmentLine)
        {
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);
                var melting = new WaxBeadMelting { TemperatureLimit = 100f };

                WaxLot AddSingleBeadLot(string shape, WaxKind kind, Vector3Int colourUnits)
                {
                    var totals = WaxColorTotals.FromUnits(colourUnits, WaxBeadMelting.ParticlesPerBead);
                    var lot = new WaxLot(state.NextLotId++, shape, WaxBeadMelting.GramsPerBead, totals,
                        kind, WaxGlitterKind.None, 0, false);
                    state.Lots.Add(lot);
                    return lot;
                }

                var duck = AddSingleBeadLot("duck", WaxKind.Runny, WaxParticleColor.RedUnits);
                var octagon = AddSingleBeadLot("octagon", WaxKind.Tenacious, WaxParticleColor.GoldUnits);
                var heart = AddSingleBeadLot("heart", WaxKind.GlueGun, WaxParticleColor.PaletteUnits(3));

                Require(WaxWorkshopAdapter.TryLoadFromTray(state, transactions, state.NextTransactionId++,
                        duck.LotId, melting, WaxKind.Tenacious, bulk: false)
                    && WaxWorkshopAdapter.TryLoadFromTray(state, transactions, state.NextTransactionId++,
                        octagon.LotId, melting, WaxKind.Tenacious, bulk: false)
                    && WaxWorkshopAdapter.TryLoadFromTray(state, transactions, state.NextTransactionId++,
                        heart.LotId, melting, WaxKind.Tenacious, bulk: false),
                    "349 アヒル・八角形・ハートの3形混載に失敗しました。");

                Require(melting.LoadedBeadCount == 3
                    && melting.InputGrams == 0.9m
                    && melting.ShapeIdForBead(0) == "duck"
                    && melting.ShapeIdForBead(1) == "octagon"
                    && melting.ShapeIdForBead(2) == "heart",
                    "349 混載後の粒ごとの形または合計グラムが不一致です。");

                int emitted = 0;
                var colourTotals = WaxColorTotals.Zero;
                var kindCounts = new Dictionary<WaxKind, int>();
                melting.Heating = true;
                for (int step = 0; step < 7200 && melting.RemainingPortions > 0; step++)
                {
                    melting.Step(WaxFluidSimulation.StepSeconds, WaxKind.Tenacious, (bead, first, count) =>
                    {
                        Vector3Int colour = melting.ColorUnitsForBead(bead);
                        colourTotals += WaxColorTotals.FromUnits(colour, count);
                        for (int portion = first; portion < first + count; portion++)
                        {
                            WaxKind kind = melting.KindForPortion(bead, portion, WaxKind.Tenacious);
                            kindCounts.TryGetValue(kind, out int prev);
                            kindCounts[kind] = prev + 1;
                        }
                        emitted += count;
                        return true;
                    });
                }

                long expectedParticles = WaxWorkshopAdapter.ParticlesForGrams(0.9m);
                WaxColorTotals expectedColour =
                    WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead)
                    + WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead)
                    + WaxColorTotals.FromUnits(WaxParticleColor.PaletteUnits(3), WaxBeadMelting.ParticlesPerBead);

                Require(melting.RemainingPortions == 0 && melting.SolidGrams == 0m && emitted == expectedParticles,
                    $"349 3形混載の溶融粒子数が不一致です（実際={emitted}, 期待={expectedParticles}）。");
                Require(colourTotals == expectedColour,
                    "349 3形混載の溶融後の色合計が一致しません。");
                Require(kindCounts.Count == 3
                    && kindCounts[WaxKind.Runny] == WaxBeadMelting.ParticlesPerBead
                    && kindCounts[WaxKind.Tenacious] == WaxBeadMelting.ParticlesPerBead
                    && kindCounts[WaxKind.GlueGun] == WaxBeadMelting.ParticlesPerBead,
                    "349 3形混載の溶融後の種類内訳が一致しません。");

                onJudgmentLine?.Invoke("[349] PASS 3形混載（duck/octagon/heart・0.9g）の粒子化（3000粒子）と色・種類内訳の保持");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        private static void CheckMixedShapeMeltingGpu(Action<string> onJudgmentLine)
        {
            if (!SystemInfo.supportsComputeShaders) return;
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null || lit == null) return;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState();
                var transactions = new WaxProductTransactions(state, save);

                using var fluid = new WaxFluidSimulation();
                fluid.Initialize(shader);
                fluid.ResetMelting();
                using var stage = new WaxMeltingStage(null, lit, fluid);
                var melting = new WaxBeadMelting(fluid.PortionsPerBead) { TemperatureLimit = 100f };

                var entries = new (string Shape, WaxKind Kind, Vector3Int Colour)[]
                {
                    ("duck", WaxKind.Runny, WaxParticleColor.RedUnits),
                    ("octagon", WaxKind.Tenacious, WaxParticleColor.GoldUnits),
                    ("heart", WaxKind.GlueGun, WaxParticleColor.PaletteUnits(3)),
                    ("paw", WaxKind.Sunflower, WaxParticleColor.PaletteUnits(6)),
                };

                var expectedColour = WaxColorTotals.Zero;
                foreach (var (shape, kind, colour) in entries)
                {
                    var totals = WaxColorTotals.FromUnits(colour, WaxBeadMelting.ParticlesPerBead);
                    var lot = new WaxLot(state.NextLotId++, shape, WaxBeadMelting.GramsPerBead, totals,
                        kind, WaxGlitterKind.None, 0, false);
                    state.Lots.Add(lot);
                    Require(WaxWorkshopAdapter.TryLoadFromTray(state, transactions, state.NextTransactionId++,
                        lot.LotId, melting, WaxKind.Tenacious, bulk: false),
                        $"349 GPU検証の {shape} 混載に失敗しました。");
                    expectedColour += WaxColorTotals.FromUnits(colour, fluid.PortionsPerBead);
                }

                stage.Update(true, melting);
                for (int i = 0; i < entries.Length; i++)
                {
                    Require(stage.BeadActive(i), $"349 粒 {i} ({entries[i].Shape}) が表示状態ではありません。");
                    Mesh beadMesh = stage.BeadMesh(i);
                    Require(beadMesh != null && beadMesh.name == entries[i].Shape,
                        $"349 粒 {i} の表示メッシュが {entries[i].Shape} ではありません（実際={beadMesh?.name}）。");
                }

                melting.Heating = true;
                for (int step = 0; step < 7200 && melting.RemainingPortions > 0; step++)
                {
                    melting.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, (bead, first, count) =>
                        stage.Emit(bead, first, count, melting.Temperature, melting));
                    fluid.SetSpoonTemperature(melting.SpoonTemperature);
                }

                int expectedCount = entries.Length * fluid.PortionsPerBead;
                Require(melting.RemainingPortions == 0 && fluid.Count == expectedCount,
                    $"349 4形混載のGPU溶融粒子数が不一致です（実際={fluid.Count}, 期待={expectedCount}）。");
                RequireTotals(fluid, expectedCount, expectedColour, "349 4形混載GPU溶融後の色保存");

                var kinds = new uint[fluid.Count];
                fluid.ReadParticleKinds(kinds);
                foreach (var entry in entries)
                {
                    int actual = kinds.Count(k => k == (uint)entry.Kind);
                    Require(actual == fluid.PortionsPerBead,
                        $"349 4形混載GPU溶融後の {entry.Kind} 粒子数が不一致です（実際={actual}, 期待={fluid.PortionsPerBead}）。");
                }

                onJudgmentLine?.Invoke($"[349] PASS 4形混載（duck/octagon/heart/paw）の粒別メッシュ表示とGPU粒子化（{expectedCount}粒子）・色・種類保存");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }
    }
}
#endif
