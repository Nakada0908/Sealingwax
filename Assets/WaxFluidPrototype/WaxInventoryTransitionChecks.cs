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
    public sealed partial class WaxFluidDemo
    {
        [MenuItem("シーリングワックス/検証/個別チェック/187A 在庫の色表示キャッシュ")]
        public static void CheckInventoryColorCache()
        {
            foreach (object _ in RunInventoryColorCacheChecks(line => Debug.Log(line))) { }
        }

        internal static IEnumerable<object> RunInventoryColorCacheChecks(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            if (reportProgress?.Invoke("在庫の色表示キャッシュ", 0f) == true) yield break;
            var batch = new WaxBeadMelting();
            Require(batch.AddBatch(), "187A: 在庫色表示検証の仕込みに失敗しました。");
            var composition = new Dictionary<Vector3Int, int>
            {
                { WaxParticleColor.RedUnits, 40 }, { WaxParticleColor.GoldUnits, 100 },
                { new Vector3Int(12345, 54321, 98765), 40 },
                { WaxParticleColor.PaletteUnits(WaxParticleColor.BlackIndex), 20 }
            };
            DateTime created = new(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc);
            WaxSpoonFilm film = WaxSpoonFilm.TryCreate(batch, composition, 187, created);
            WaxSpoonFilm other = WaxSpoonFilm.TryCreate(batch, composition, 187, created);
            Require(film != null && other != null, "187A: 在庫色表示検証用のシートを生成できません。");

            var host = new GameObject("187A 在庫の色表示キャッシュ") { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            var demo = host.AddComponent<WaxFluidDemo>();
            try
            {
                // Reproduce the original detail panel's sort and label formatting, including equal shares.
                var original = (WaxSpoonFilmColor[])film.Colors.Clone();
                var expected = (WaxSpoonFilmColor[])film.Colors.Clone();
                Array.Sort(expected, static (a, b) => b.Fraction.CompareTo(a.Fraction));
                var first = demo.GetOrCreateFilmColorDisplay(film);
                Require(first.sorted.Length == expected.Length && first.labels.Length == expected.Length,
                    "187A: 色表示の件数が変わりました。");
                for (int i = 0; i < expected.Length; i++)
                {
                    WaxSpoonFilmColor part = expected[i];
                    Require(first.sorted[i].Units == part.Units && first.sorted[i].Fraction == part.Fraction
                        && first.labels[i] == $"{ResolveColorChipName(part.Units)} {part.Fraction:P0}",
                        "187A: チップ色・表示順または割合ラベルが変わりました。");
                    Require(film.Colors[i].Units == original[i].Units && film.Colors[i].Fraction == original[i].Fraction,
                        "187A: シートの記録色が書き換わりました。");
                }
                var second = demo.GetOrCreateFilmColorDisplay(film);
                var third = demo.GetOrCreateFilmColorDisplay(film);
                Require(ReferenceEquals(first.sorted, second.sorted) && ReferenceEquals(first.labels, second.labels)
                    && ReferenceEquals(first.sorted, third.sorted) && ReferenceEquals(first.labels, third.labels),
                    "187A: 同じシートの色表示が再生成されました。");
                var separate = demo.GetOrCreateFilmColorDisplay(other);
                Require(!ReferenceEquals(first.sorted, separate.sorted) && !ReferenceEquals(first.labels, separate.labels),
                    "187A: 別のシートで色表示キャッシュが共有されました。");

                Require(demo.spoonFilmStock.TryAdd(film), "187A: 検証用の在庫追加に失敗しました。");
                demo.spoonFilm = other;
                demo.PruneFilmIconCache();
                Require(demo.filmColorDisplayCache.Count == 2, "187A: 在庫または使用中の色表示が破棄されました。");
                demo.spoonFilm = null;
                demo.PruneFilmIconCache();
                Require(demo.filmColorDisplayCache.Count == 1
                    && ReferenceEquals(demo.GetOrCreateFilmColorDisplay(film).sorted, first.sorted),
                    "187A: 使用を終えたシートだけを破棄できません。");
                Require(demo.spoonFilmStock.TryTake(film), "187A: 検証用の在庫取り出しに失敗しました。");
                demo.PruneFilmIconCache();
                Require(demo.filmColorDisplayCache.Count == 0, "187A: 在庫から消えたシートの色表示が残りました。");
                var recreated = demo.GetOrCreateFilmColorDisplay(film);
                Require(!ReferenceEquals(first.sorted, recreated.sorted) && !ReferenceEquals(first.labels, recreated.labels),
                    "187A: 破棄された色表示が再利用されました。");
                demo.ReleaseInventoryResources();
                Require(demo.filmColorDisplayCache.Count == 0, "187A: リソース全消去後も色表示が残りました。");
            }
            finally
            {
                demo.ReleaseInventoryResources();
                UnityEngine.Object.DestroyImmediate(host);
            }
            onJudgmentLine?.Invoke("PASS 187A 在庫色表示: 色・順序・割合ラベルの一致、同一シートでの再利用、既存キャッシュ破棄との連動");
            yield return null;
        }

        [MenuItem("シーリングワックス/検証/個別チェック/191a・193 在庫と状態遷移")]
        public static void CheckInventoryTransitions()
        {
            foreach (object _ in RunInventoryTransitionChecks(line => Debug.Log(line))) { }
        }

        internal static IEnumerable<object> RunInventoryTransitionChecks(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, "191a: Compute Shader 対応環境が必要です。");
            ComputeShader shader = AssetDatabase.LoadAssetAtPath<ComputeShader>(
                "Assets/WaxFluidPrototype/WaxFluid.compute");
            Shader lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(shader != null && lit != null, "191a: 検証用シェーダーが見つかりません。");

            var checks = new (string name, Action<WaxFluidDemo> check)[]
            {
                ("剥取りの失敗と再試行・残量の二重消費防止", demo => demo.CheckResidueTransactions()),
                ("手動確定と切替・こぼれのみ・残量下限・在庫満杯", demo => demo.CheckPourCompletion()),
                ("旧ペラペラ製造の所持0・上限・混合満杯", demo => demo.CheckThinSheetManufacturing()),
                ("仕込み中の蝋種選択", demo => demo.CheckWaxKindSelection()),
                ("池膜の返却・Reset・押印消費", demo => demo.CheckPoolFilmReturns()),
                ("未接地の配置禁止と接地後の配置", demo => demo.CheckGroundedPlacement()),
                ("193-1 接地した最大連結塊への配置", demo => demo.CheckGroundedConnectedPool()),
                ("193-6 未融解ビーズの注ぎと粒子保存", demo => demo.CheckUnmeltedBeadPour()),
                ("193-6 未融解ビーズの返却", demo => demo.CheckUnmeltedBeadReturn()),
                ("193-7 試験プリセットの由来と回収禁止", demo => demo.CheckPresetOrigin()),
                ("193-4 在庫満杯で開始失敗", demo => demo.CheckBlockedPresetStart()),
                ("下地の返却・満杯・加熱消費", demo => demo.CheckUnderlayReturns()),
            };

            int completed = 0;
            foreach (var (name, check) in checks)
            {
                if (reportProgress?.Invoke(name, completed / (float)(checks.Length + 1)) == true)
                    yield break;
                foreach (var demo in InventoryCheckDemo("191a " + name, shader, lit))
                    check(demo);
                onJudgmentLine?.Invoke("PASS " + name);
                completed++;
                yield return null;
            }
            if (reportProgress?.Invoke("Standard/Fine 残量サイズ", completed / (float)(checks.Length + 1)) == true)
                yield break;
            WaxSpoonFilmChecks.Run();
            onJudgmentLine?.Invoke("PASS Standard/Fine 同質量の残量サイズと在庫境界");
        }

        internal static IEnumerable<object> RunFinishedPieceChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            return RunFinishedPieceTrial("233 完成品の確定と保持", reportProgress,
                (demo, save, initial) => demo.CheckFinishedPiece(save, initial, onJudgmentLine));
        }

        internal static IEnumerable<object> RunAppearanceSnapshotChecks(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            foreach (bool painted in new[] { false, true })
            {
                string name = painted ? "244 ペン塗布あり" : "244 ペン塗布なし";
                foreach (var step in RunFinishedPieceTrial(name, reportProgress, (demo, save, initial) =>
                {
                    demo.CheckAppearanceSnapshot(save, initial.pieces, painted);
                    onJudgmentLine?.Invoke($"PASS {name} 高さ・被覆率・主色・保存バイト列・2回の読込後の件数");
                }))
                    yield return step;
                yield return null;
            }
        }

        private static IEnumerable<object> RunFinishedPieceTrial(string name, Func<string, float, bool> reportProgress,
            Action<WaxFluidDemo, WaxProductSave, (int pieces, int particles, WaxColorTotals colour)> check)
        {
            if (reportProgress?.Invoke(name, 0f) == true) yield break;
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            var lit = Shader.Find("Universal Render Pipeline/Lit");
            Require(SystemInfo.supportsComputeShaders && shader != null && lit != null,
                "成形検証に必要なシェーダーを使用できません。");
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            WaxStampHead generated = null;
            try
            {
                var head = WaxStampHead.LoadSnowflake(out generated);
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                foreach (var demo in InventoryCheckDemo(name, shader, lit))
                {
                    demo.LoadProductState(save);
                    demo.fluid.SetStampMode(WaxStampMode.Product, head);
                    var initial = demo.PrepareFinishedPiece();
                    foreach (var step in demo.PressAndReleaseForCheck(reportProgress))
                        yield return step;
                    if (demo.CanFinishPiece) check(demo, save, initial);
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                Directory.Delete(directory, true);
            }
        }

        private (int pieces, int particles, WaxColorTotals colour) PrepareFinishedPiece()
        {
            // 09-11 の十分な蝋の配置を、注ぎ済みの粒子として通常の捕捉経路に渡す。
            WaxPatternFormingChecks.PrepareFormingPile(fluid);
            var positions = Positions(fluid);
            float temperature = fluid.Temperature;
            var glitter = new Vector3Int[positions.Length];
            for (int i = 0; i < positions.Length; i++)
            {
                positions[i].w = 1f;
                glitter[i] = new Vector3Int(1, 2, 0);
            }
            fluid.ResetMelting();
            Require(fluid.TryAppendParticles(positions, positions.Length, temperature: temperature, glitter: glitter)
                && fluid.CapturePouredWax(), "233 注いだ蝋を捕捉できません。");
            fluid.Reset();
            Require(!CanFinishPiece, "233 押印前に確定できます。");
            return (productState.FinishedPieces.Count, positions.Length, fluid.ExpectedColorUnits);
        }

        private IEnumerable<object> PressAndReleaseForCheck(Func<string, float, bool> reportProgress,
            Func<string, string> logStage = null)
        {
            void CheckStage(bool condition, string stage, string failure)
                => Require(condition, logStage?.Invoke(stage) ?? failure);

            gapIndex = Array.IndexOf(LoweredStampHeights, WaxFluidSimulation.RimPressGap);
            TogglePress();
            logStage?.Invoke(pressed ? "押下成立" : "押下不成立");
            for (int i = 0; i < WaxPatternFormingChecks.MaxPressSteps && fullPressAt < 0f; i++)
            {
                Advance();
                if (i == 0) logStage?.Invoke("押下後の初回ステップ");
                if (i % 8 == 7) yield return null;
            }
            logStage?.Invoke(fullPressAt >= 0f ? "下限到達" : "下限未到達");
            CheckStage(fluid.FormedStamp != null, "FormedStamp", "233 成形または押印中の確定条件が不正です。");
            CheckStage(!CanFinishPiece, "押印中の確定拒否", "233 成形または押印中の確定条件が不正です。");
            fluid.ReadThermalSummary(measureHeadContact: true);
            for (int i = 0; i < WaxHeadReleaseChecks.MaximumWaitSteps && !fluid.CanReleaseHead; i++)
            {
                Advance();
                if (i % 8 != 7) continue;
                fluid.ReadThermalSummary(measureHeadContact: true);
                if (reportProgress?.Invoke("押印した蝋を冷却中", i / (float)WaxHeadReleaseChecks.MaximumWaitSteps) == true)
                    yield break;
                yield return null;
            }
            CheckStage(fluid.CanReleaseHead, "離型の目安", "233 離型の目安に到達しません。");
            TogglePress();
            CheckStage(releasing, "離型開始", "233 離型中に確定できます。");
            CheckStage(!CanFinishPiece, "離型中の確定拒否", "233 離型中に確定できます。");
            for (int i = 0; i < WaxPatternFormingChecks.MaxPressSteps && releasing; i++)
            {
                Advance();
                if (i % 8 == 7) yield return null;
            }
            CheckStage(CanFinishPiece, "離型後の確定可否", "233 離型後の確定条件が不正です。");
        }

        private void CheckFinishedPiece(WaxProductSave save, (int pieces, int particles, WaxColorTotals colour) initial,
            Action<string> onJudgmentLine)
        {
            var (before, particleCount, batchColour) = initial;
            Require(fluid.ReadColorTotals() == batchColour, "233 離型後の色合計が不正です。");
            Require(TryFinishPiece() && productState.FinishedPieces.Count == before + 1,
                "233 完成品が1件増えません。");
            var piece = productState.FinishedPieces[before];
            Require(piece.ParticleCount == particleCount && piece.PortionsPerBead == fluid.PortionsPerBead
                && piece.ColourTotals == batchColour
                && piece.Location == WaxPieceLocation.Hand
                && piece.HeadId == "default" && piece.SizeMm == WaxFluidSimulation.StampRadius * 2f
                && piece.GlitterKind == WaxGlitterKind.Silver && piece.GlitterUnits == 3L * particleCount
                && piece.MarbleSeed == 0 && piece.PenColor == null, "233 完成品の記録が一致しません。");
            onJudgmentLine?.Invoke("PASS 233 離型後に完成品が1件増加し、色合計とラメの記録が一致");
            Require(!TryFinishPiece() && productState.FinishedPieces.Count == before + 1
                && productState.IsCommitted(finishTransactionId) && save.Generation == 1,
                "233 二重確定または取引IDの記録漏れです。");
            onJudgmentLine?.Invoke("PASS 233 二重確定の防止");
            Require(fluid.FormedStamp == null && fluid.Count == 0 && !fluid.HasPouredInitialState,
                "233 机に成形済みスタンプまたはプールが残っています。");
            onJudgmentLine?.Invoke("PASS 233 成形済みスタンプとプールの除去");
            var loaded = save.Load();
            Require(loaded.FinishedPieces.Count == before + 1 && loaded.FinishedPieces[before].ColourTotals == batchColour
                && loaded.FinishedPieces[before].ParticleCount == particleCount
                && loaded.FinishedPieces[before].PortionsPerBead == piece.PortionsPerBead
                && loaded.FinishedPieces[before].GlitterUnits == piece.GlitterUnits
                && loaded.IsCommitted(finishTransactionId), "233 再読込後の完成品または取引が一致しません。");
            onJudgmentLine?.Invoke("PASS 233 再読込後の完成品件数と色合計の一致");
        }

        private void CheckAppearanceSnapshot(WaxProductSave save, int before, bool painted)
        {
            const int size = WaxFinishedPiece.SnapshotResolution;
            const int middle = size / 2;
            var formed = fluid.FormedStamp;
            var origin = new Vector2(formed.Plane.x, formed.CenterZ);
            var picker = new WaxFreehandSurfacePicker();
            picker.BuildHeights(fluid, origin, formed.Plane.y, VisualRadius);

            // 確定すると成形面が消えるため、先にセル中心の実測値を取る。
            const float pitch = WaxFinishedPiece.SnapshotSizeMm / size;
            var center = new Vector2(pitch * 0.5f, pitch * 0.5f);
            float fill = WaxStampHeightfield.Sample(formed.LocalFill, center);
            float centerHeight = fill > 0f
                ? formed.Plane.y + formed.Plane.z * center.x + Mathf.Min(WaxStampHeightfield.Sample(formed.Heightfield, center), fill)
                : picker.SampleHeightLocal(center.x, center.y);
            float rimHeight = picker.SampleHeightLocal((middle - 0.5f) * pitch, 8.5f * pitch);
            Require(centerHeight > 0f && rimHeight > 0f, "244 中央またはふちの高さを取得できません。");
            Require(TryFinishPiece() && productState.FinishedPieces.Count == before + 1, "244 確定に失敗しました。");
            var piece = productState.FinishedPieces[before];
            if (painted)
            {
                Require(TryPaintFinishedPieceLocal(Vector2.zero, Vector2.zero, WaxFreehandPenLayer.DefaultRadius,
                    WaxPenColor.Blue, saveState: true), "244 完成台の中央の柄に塗布できません。");
                Require(piece.HasPaintStrokes, "244 中央の柄の塗布データが記録されていません。");
            }
            Require(piece.HeightMapBase64 != null && piece.PenMapBase64 != null, "244 外観マップがありません。");
            var heights = WaxFinishedPiece.RestoreHeightMap(piece.HeightMapBase64);
            Require(Mathf.Abs(heights[middle, middle] - centerHeight) <= 0.01f
                && Mathf.Abs(heights[middle + 8, size - 1] - rimHeight) <= 0.01f,
                "244 中央またはふちの復元高さが実測値と一致しません。");
            var paint = WaxFinishedPiece.RestorePenMap(piece.PenMapBase64);
            int coverage = 0;
            foreach (Color32 cell in paint) coverage += cell.a;
            Require(painted ? coverage > 0 && piece.PenColor == WaxPenColor.Blue
                && paint[middle, middle].Equals(new Color32(36, 117, 235, 255))
                : coverage == 0 && piece.PenColor == null, "244 被覆率または主色が一致しません。");

            byte[] heightBytes = Convert.FromBase64String(piece.HeightMapBase64);
            byte[] penBytes = Convert.FromBase64String(piece.PenMapBase64);
            for (int i = 0; i < 2; i++)
            {
                LoadProductState(save);
                Require(productState.FinishedPieces.Count == before + 1, "244 読込後の完成品件数が変わりました。");
                var loaded = productState.FinishedPieces[before];
                Require(loaded.PieceId == piece.PieceId && loaded.PenColor == piece.PenColor
                    && heightBytes.SequenceEqual(Convert.FromBase64String(loaded.HeightMapBase64))
                    && penBytes.SequenceEqual(Convert.FromBase64String(loaded.PenMapBase64)),
                    "244 読込後の外観データが一致しません。");
            }
        }

        private static IEnumerable<WaxFluidDemo> InventoryCheckDemo(string name, ComputeShader shader, Shader lit,
            WaxParticleResolution resolution = WaxParticleResolution.Standard)
        {
            var host = new GameObject(name) { hideFlags = HideFlags.HideAndDontSave };
            host.SetActive(false);
            var demo = host.AddComponent<WaxFluidDemo>();
            try
            {
                using var simulation = new WaxFluidSimulation(resolution);
                simulation.Initialize(shader);
                demo.fluid = simulation;
                demo.beadMelting = new WaxBeadMelting(simulation.PortionsPerBead);
                demo.thinSheetStock = new WaxThinSheetStock(simulation.PortionsPerBead);
                var cameraObject = new GameObject("Wax Camera", typeof(Camera)) { hideFlags = HideFlags.HideAndDontSave };
                cameraObject.transform.SetParent(host.transform, false);
                demo.demoCamera = cameraObject.GetComponent<Camera>();
                demo.stamp = new GameObject("stamp") { hideFlags = HideFlags.HideAndDontSave };
                demo.stamp.transform.SetParent(host.transform, false);
                using var surface = new WaxFluidSurfaceRenderer(demo.demoCamera, simulation);
                using var density = new WaxDensityFieldRenderer(demo.demoCamera, simulation);
                using var stage = new WaxMeltingStage(host.transform, lit, simulation);
                Require(density.Error == null, density.Error);
                demo.surfaceRenderer = surface;
                demo.densityRenderer = density;
                demo.meltingStage = stage;
                yield return demo;
            }
            finally
            {
                // The using declarations own the test resources.
                demo.finishedPieceWorkspace?.Dispose();
                demo.finishedPieceWorkspace = null;
                demo.fluid = null;
                demo.surfaceRenderer = null;
                demo.densityRenderer = null;
                demo.meltingStage = null;
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        private void PrepareInventoryCheckPour(int residue, int normal, int spilled = 0,
            bool solid = true, bool grounded = true)
        {
            meltingMode = true;
            ResetTrial();
            selectedBeads.Clear();
            Array.Clear(selectedBeadCounts, 0, selectedBeadCounts.Length);
            AddSelectedBead(WaxParticleColor.RedIndex);
            Require(PrepareBeadBatch(), "検証用の仕込みができません。");
            Require(residue + normal + spilled == beadMelting.BatchParticleCount,
                "検証用粒子数が投入量と一致しません。");
            beadMelting.Heating = true;
            for (int i = 0; i < 60 && beadMelting.SolidGrams > 0m; i++)
                beadMelting.Step(1f, fluid.Kind, (_, _, _) => true);
            beadMelting.Heating = false;
            Require(beadMelting.SolidGrams == 0m, "検証用ビーズが融解しません。");

            var particles = new Vector4[residue + normal + spilled];
            Array.Fill(particles, new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + 1f, 0f, 0f), 0, residue);
            Array.Fill(particles, new Vector4(2f, grounded ? fluid.CollisionRadius : 10f, 0f, 1f),
                residue, normal + spilled);
            Require(fluid.TryAppendParticles(particles, particles.Length, temperature:
                solid ? WaxThermalModel.AmbientTemperature : WaxThermalModel.InitialWaxTemperature),
                "検証用の残量と流出蝋を準備できません。");
            fluid.SetInventoryCheckPourCounts(normal, spilled);
        }

        private void CheckResidueTransactions()
        {
            PrepareInventoryCheckPour(400, 599, 1, solid: false);
            int count = fluid.Count;
            CollectSpoonPeel();
            Require(spoonFilmStock.Count == 0 && thinSheetStock.MixedGrams == 0m
                && lastSpoonResidueDestination == SpoonResidueDestination.None
                && meltingMode && beadMelting.HasBatch && fluid.Count == count && !fluid.HasPouredInitialState,
                "未固化の剥取り失敗で在庫または注ぎ確定状態が変化しました。");

            fluid.SetAllParticleTemperaturesForDebug(WaxThermalModel.AmbientTemperature);
            WaxColorTotals fullColor = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits,
                WaxBeadMelting.DefaultBatchParticles);
            for (int i = 0; i < 10; i++) thinSheetStock.MeltUnsoldSeal(fullColor, true);
            CollectSpoonPeel();
            Require(spoonFilmStock.Count == 0 && thinSheetStock.MixedGrams == WaxThinSheetStock.MixedCapacityGrams
                && lastSpoonResidueDestination == SpoonResidueDestination.None
                && meltingMode && beadMelting.HasBatch && fluid.Count == count && !fluid.HasPouredInitialState,
                "混合満杯で剥取り失敗した際に在庫または注ぎ確定状態が変化しました。");

            // Free space through the stock's real consumption method, then retry the same residue.
            var mixed = new WaxBeadMelting();
            Require(thinSheetStock.TryPrepareMixedBatch(mixed), "混合在庫を空けられません。");
            decimal before = thinSheetStock.MixedGrams;
            CollectSpoonPeel();
            Require(!meltingMode && !beadMelting.HasBatch && fluid.Count == 600
                && lastSpoonResidueDestination == SpoonResidueDestination.MixedStock
                && spoonFilmStock.Count == 0 && thinSheetStock.MixedGrams - before == 0.12m,
                "剥取り成功で混合在庫だけを増やし、注ぎを終了できません。");
            CompleteSpoonFilm();
            CollectSpoonPeel();
            Require(spoonFilmStock.Count == 0 && thinSheetStock.MixedGrams - before == 0.12m,
                "消費済みの残量から再生成または再回収しました。");
            PrepareInventoryCheckPour(1000, 0);
            before = thinSheetStock.MixedGrams;
            CollectSpoonPeel();
            Require(meltingMode && !beadMelting.HasBatch && fluid.Count == 0
                && lastSpoonResidueDestination == SpoonResidueDestination.MixedStock
                && thinSheetStock.MixedGrams - before == 0.3m && spoonFilmStock.Count == 0,
                "一滴も注いでいない固化蝋を回収して空のスプーンに戻れません。");
        }

        private void CheckPourCompletion()
        {
            PrepareInventoryCheckPour(400, 1, 599);
            CompleteSpoonFilm();
            Require(!meltingMode && !beadMelting.HasBatch && fluid.Count == 600
                && spoonFilmStock.Count == 1 && lastSpoonResidueDestination == SpoonResidueDestination.Sheet,
                "手動の注ぎ完了がシート生成と押印への引継ぎを同時に確定しません。");
            // The recipe is red, but the fixture's actual particles (x >= 0) are gold.
            Require(spoonFilmStock.Sheets[0].Colors.Length == 1
                && spoonFilmStock.Sheets[0].Colors[0].Units == WaxParticleColor.GoldUnits
                && spoonFilmStock.Sheets[0].Colors[0].Fraction == 1f,
                "手動確定したシートに実残量の色が記録されていません。");
            CompleteSpoonFilm();
            CollectSpoonPeel();
            SelectTrialMode(false);
            Require(spoonFilmStock.Count == 1 && thinSheetStock.MixedGrams == 0m
                && spoonFilmStock.Sheets[0].ResidueParticleCount == 400,
                "シート化した残量を再生成・混合回収したか、こぼれを残量に含めました。");

            PrepareInventoryCheckPour(400, 0, 600);
            SelectTrialMode(false);
            Require(!meltingMode && spoonFilmStock.Count == 1
                && lastSpoonResidueDestination == SpoonResidueDestination.Discarded,
                "こぼれのみでシートを作成しました。");
            PrepareInventoryCheckPour(39, 961);
            CompleteSpoonFilm();
            Require(!meltingMode && spoonFilmStock.Count == 1
                && lastSpoonResidueDestination == SpoonResidueDestination.Discarded,
                "残量下限未満で在庫が増えたか、注ぎが終了しません。");

            FillInventoryCheckFilmStock();
            PrepareInventoryCheckPour(400, 600);
            CompleteSpoonFilm();
            Require(!meltingMode && !beadMelting.HasBatch && fluid.Count == 600
                && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity
                && lastSpoonResidueDestination == SpoonResidueDestination.Discarded,
                "在庫満杯での手動の注ぎ確定が不正です。");
            Require(spoonFilmStock.TryTake(out _), "新しい生成用の空き枠を作れません。");
            PrepareInventoryCheckPour(400, 600);
            SelectTrialMode(false);
            Require(!meltingMode && !beadMelting.HasBatch && fluid.Count == 600
                && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity
                && lastSpoonResidueDestination == SpoonResidueDestination.Sheet,
                "押印モード切替で同じ注ぎ確定・シート生成ができません。");
        }

        private void CheckThinSheetManufacturing()
        {
            WaxKind kind = fluid.Kind;
            waxKindStock.Consume(kind, waxKindStock.CountOf(kind));
            thinSheetBeads = 1;
            Require(!TryMakeThinSheet() && thinSheetStock.Count == 0 && thinSheetStock.MixedGrams == 0m,
                "所持0で旧ペラペラの残量が増えました。");
            thinSheetBeads = WaxThinSheetStock.MaxBeads;
            waxKindStock.Add(kind, thinSheetBeads - 1);
            Require(!TryMakeThinSheet() && thinSheetStock.Count == 0 && thinSheetStock.MixedGrams == 0m
                && waxKindStock.CountOf(kind) == thinSheetBeads - 1, "所持が1粒不足しても製造できました。");
            waxKindStock.Add(kind, 2);
            Require(TryMakeThinSheet() && thinSheetStock.Count == WaxThinSheetStock.Capacity
                && thinSheetStock.MixedGrams == 0.3m && waxKindStock.CountOf(kind) == 1,
                "旧ペラペラの上限製造で投入分が消費されません。");
            thinSheetBeads = 2;
            waxKindStock.Add(kind, 1);
            Require(!TryMakeThinSheet() && waxKindStock.CountOf(kind) == 2 && thinSheetStock.MixedGrams == 0.3m,
                "シート満杯で生成または所持蝋消費が起きました。");
            thinSheetStock = new WaxThinSheetStock();
            for (int i = 0; i < 10; i++)
                thinSheetStock.MeltUnsoldSeal(WaxParticleColor.BatchColorUnits, true);
            thinSheetBeads = 1;
            Require(!TryMakeThinSheet() && waxKindStock.CountOf(kind) == 2
                && thinSheetStock.Count == 0 && thinSheetStock.MixedGrams == 15m,
                "混合満杯で投入分を失いました。");
        }

        private void CheckWaxKindSelection()
        {
            SelectWaxKind(WaxKind.Runny);
            Require(fluid.Kind == WaxKind.Runny && CanSelectWaxKind, "仕込み前の種類選択ができません。");
            meltingMode = true;
            Require(beadMelting.AddBatch(), "検証用ビーズを仕込めません。");
            float melt = fluid.MeltingTemperature;
            Require(!CanSelectWaxKind, "仕込み中に共通の種類選択 gate が開いています。");
            SelectWaxKind(WaxKind.Tenacious);
            Require(fluid.Kind == WaxKind.Runny && fluid.MeltingTemperature == melt,
                "仕込み中のユーザー選択で物性が変更されました。");
            beadMelting.Reset();
            SelectWaxKind(WaxKind.Tenacious);
            Require(fluid.Kind == WaxKind.Tenacious, "仕込み終了後に種類選択が復帰しません。");
        }

        private void FillInventoryCheckFilmStock()
        {
            while (spoonFilmStock.Count < WaxSpoonFilmStock.Capacity)
                Require(spoonFilmStock.TryAdd(WaxSpoonFilm.CreateForDebug(WaxParticleColor.RedIndex,
                    spoonFilmStock.Count, DateTime.UtcNow)), "検証用の満杯在庫を作れません。");
        }

        private void CheckPoolFilmReturns()
        {
            PrepareInventoryCheckPour(400, 600);
            CompleteSpoonFilm();
            WaxSpoonFilm film = spoonFilmStock.Sheets[0];
            PlacePoolFilm();
            Require(densityRenderer.PoolFilmSheet?.Film == film && spoonFilmStock.Count == 0,
                "池膜の配置で1枚を消費できません。");
            FillInventoryCheckFilmStock();
            ReturnPoolFilm();
            Require(densityRenderer.PoolFilmSheet?.Film == film && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity,
                "満杯で膜を戻すと配置が消えました。");
            ResetTrial(); // R と両方のリセットボタンが呼ぶ共通処理
            Require(densityRenderer.PoolFilmSheet?.Film == film && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity
                && SheetPlacementStatusText.Contains("満杯"), "満杯で R/Reset すると配置が消えたか、状態が表示されません。");
            SelectTrialMode(true);
            Require(!meltingMode && densityRenderer.PoolFilmSheet?.Film == film,
                "満杯でモードを変えると配置が消えました。");
            Require(spoonFilmStock.TryTake(out _), "返却用の空き枠を作れません。");
            ResetTrial();
            Require(densityRenderer.PoolFilmSheet == null && spoonFilmStock.Contains(film)
                && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity, "未消費の Reset で返却できません。");
            selectedInventoryFilm = film;
            PlacePoolFilm();
            ReturnPoolFilm();
            Require(densityRenderer.PoolFilmSheet == null && spoonFilmStock.Contains(film),
                "空き枠への膜のキャンセル返却に失敗しました。");
            selectedInventoryFilm = film;
            PlacePoolFilm();
            TogglePress();
            Require(densityRenderer.PoolFilmSheet?.Consumed == true, "押印開始で池膜が消費されません。");
            FillInventoryCheckFilmStock();
            ResetTrial();
            Require(densityRenderer.PoolFilmSheet == null && !spoonFilmStock.Contains(film)
                && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity, "消費済み池膜を Reset で返却しました。");
        }

        private void CheckGroundedPlacement()
        {
            PrepareInventoryCheckPour(999, 1, grounded: false);
            CompleteSpoonFilm();
            Require(fluid.HasPouredInitialState && spoonFilmStock.Count == 1,
                "空中滴のみの検証状態を作れません。");
            Require(thinSheetStock.TryMake(thinSheetColorIndex, 2), "旧ペラペラの検証在庫を作れません。");
            // The check steps synchronously in one editor frame. Sample the GPU gate
            // explicitly at each judgment, without relying on frame-based readback polling.
            fluid.ReadGroundedPoolGate();
            Require(!CanPlacePoolFilm && !CanPlaceSpoonFilmSheet && !CanPlaceThinSheet, "未接地の配置 gate が開いています。");
            PlacePoolFilm();
            PlaceSpoonFilmSheet();
            PlaceThinSheet();
            Require(!densityRenderer.HasPlacedSheet && spoonFilmStock.Count == 1 && thinSheetStock.Count == 1,
                "未接地の配置操作で在庫が消費されました。");
            for (int i = 0; i < 600 && !CanPlacePoolFilm; i++)
            {
                fluid.Step(false, RaisedStampHeight, 0f);
                fluid.ReadGroundedPoolGate();
            }
            Require(CanPlacePoolFilm && CanPlaceSpoonFilmSheet && CanPlaceThinSheet, "接地後も配置 gate が開きません。");
            PlacePoolFilm();
            Require(densityRenderer.HasPoolFilm && spoonFilmStock.Count == 0, "接地後に配置できません。");
        }

        private void CheckGroundedConnectedPool()
        {
            fluid.ResetMelting();
            float floor = WaxFluidSimulation.DomainMin.y + fluid.CollisionRadius;
            float step = fluid.ParticleSpacing;
            var points = new[]
            {
                new Vector4(-8f, floor, 0f, 1f),
                new Vector4(-8f + step, floor, 0f, 1f),
                new Vector4(-8f + 2f * step, floor + step, 0f, 1f),
                new Vector4(12f, floor + 10f, 0f, 1f),
                new Vector4(12f + step, floor + 10f, 0f, 1f),
                new Vector4(5f, floor, 0f, 1f),
            };
            Require(fluid.TryAppendParticles(points, points.Length) && fluid.CapturePouredWax(),
                "193-1 分離塊を準備できません。");
            fluid.Reset();
            fluid.ReadGroundedPoolGate();
            Require(fluid.HasGroundedPouredPool, "193-1 接地した連結塊の gate が開きません。");
            Require(fluid.GroundedPouredCenterXZ is Vector2 center
                && Vector2.Distance(center, new Vector2(-8f + step, 0f)) < 0.001f,
                "193-1 空中滴または別の接地小塊が中心に混ざりました。");
        }

        private void PreparePartialBeadForCheck()
        {
            meltingMode = true;
            ResetTrial();
            selectedBeads.Clear();
            Array.Clear(selectedBeadCounts, 0, selectedBeadCounts.Length);
            AddSelectedBead(WaxParticleColor.RedIndex);
            Require(PrepareBeadBatch(), "193-6 仕込み失敗。");
            beadMelting.Heating = true;
            for (int i = 0; i < 600 && beadMelting.RemainingPortions > fluid.PortionsPerBead * 2 / 3; i++)
            {
                meltingStage.StepBeadDrop(beadMelting, 0.1f);
                beadMelting.Step(0.1f, fluid.Kind, (bead, first, count) =>
                    meltingStage.Emit(bead, first, count, beadMelting.Temperature, beadMelting));
            }
            beadMelting.Heating = false;
            Require(fluid.Count > 0 && beadMelting.RemainingPortions > 0 && CanFinishSpoonBatch,
                "193-6 半融解状態または完了ゲートを準備できません。");
        }

        private void CheckUnmeltedBeadPour()
        {
            PreparePartialBeadForCheck();
            // Let the partly melted remainder cool below the solidification
            // boundary before pouring, so the check exercises solid motion.
            for (int i = 0; i < 60 && beadMelting.Temperature >= fluid.SolidificationTemperature; i++)
                beadMelting.Step(1f, fluid.Kind, (_, _, _) => false);
            int total = beadMelting.BatchParticleCount;
            int melted = fluid.Count;
            spoonTiltDegrees = MaxSpoonTiltDegrees;
            fluid.SetSpoonPose(spoonTiltDegrees, 0f);
            Require(MaterializeUnmeltedBeads(), "193-6 固体塊を生成できません。");
            Require(beadMelting.RemainingPortions == 0 && fluid.Count == total && fluid.LooseBeadStart == melted,
                "193-6 粒子化時の粒子数が保存されません。");
            Vector4[] solid = new Vector4[total - melted];
            fluid.ThermalState.GetData(solid, 0, melted, solid.Length);
            Require(Array.TrueForAll(solid, state => state.z > 0.5f),
                "193-6 未融解残量が固体粒子になっていません。");
            var positions = new Vector4[total - melted];
            bool fell = false;
            for (int i = 0; i < 900 && !fell; i++)
            {
                beadMelting.Step(WaxFluidSimulation.StepSeconds, fluid.Kind, (_, _, _) => false);
                fluid.SetSpoonTemperature(beadMelting.SpoonTemperature);
                fluid.Step(false, RaisedStampHeight, 0f);
                if (i % 30 != 29) continue;
                fluid.Positions.GetData(positions, 0, melted, positions.Length);
                fluid.ThermalState.GetData(solid, 0, melted, solid.Length);
                for (int a = 0; a < positions.Length && !fell; a++)
                {
                    Vector4 point = positions[a];
                    if (point.w < 0.5f || point.w >= WaxFluidSimulation.OutsideTrayParticle
                        || point.y >= WaxFluidSimulation.SpoonBaseHeight || solid[a].z < 0.5f) continue;
                    for (int b = a + 1; b < positions.Length; b++)
                    {
                        if (positions[b].w < 0.5f || positions[b].w >= WaxFluidSimulation.OutsideTrayParticle
                            || solid[b].z < 0.5f) continue;
                        if (Vector3.Distance(point, positions[b]) >= fluid.NeighborSupport) continue;
                        fell = true;
                        break;
                    }
                }
            }
            fluid.ReadPouredCount();
            Require(fell && fluid.Count == total && CanCompleteSpoonFilm,
                "193-6 固体塊が通常注ぎで池側へ移動しません。");
            int poured = fluid.PouredCount;
            CompleteSpoonFilm();
            Require(fluid.Count == poured && !beadMelting.HasBatch,
                "193-6 注ぎ完了で池の粒子数が保存されません。");
        }

        private void CheckUnmeltedBeadReturn()
        {
            PreparePartialBeadForCheck();
            decimal before = waxKindStock.GramsOf(fluid.Kind);
            decimal remaining = beadMelting.SolidGrams;
            ResetTrial();
            Require(waxKindStock.GramsOf(fluid.Kind) == before + remaining && beadReturnMessage != null
                && !beadMelting.HasBatch, "193-6 未融解残量の在庫返却または表示がありません。");
            ResetTrial();
            Require(waxKindStock.GramsOf(fluid.Kind) == before + remaining, "193-6 二重返却が発生しました。");

            // Cancellation after tipping, before any of the solid bead leaves.
            PreparePartialBeadForCheck();
            before = waxKindStock.GramsOf(fluid.Kind);
            remaining = beadMelting.SolidGrams;
            fluid.SetSpoonPose(1f, 0f);
            Require(MaterializeUnmeltedBeads(), "193-6 取消用の固体塊を生成できません。");
            ResetTrial();
            Require(waxKindStock.GramsOf(fluid.Kind) == before + remaining,
                "193-6 粒子化後の未注ぎ固体塊が返却されません。");

            // Mixed batches reserve space for their exact unmelted remainder.
            Require(thinSheetStock.MeltUnsoldSeal(WaxParticleColor.BatchColorUnits, true) == 1.5m,
                "193-6 混合ストック準備失敗。");
            Require(PrepareBeadBatch(useMixedStock: true), "193-6 混合仕込み失敗。");
            Require(thinSheetStock.MixedGrams == 0m, "193-6 混合仕込み未消費。");
            ResetTrial();
            Require(thinSheetStock.MixedGrams == 1.5m, "193-6 混合ストックに残量が戻りません。");
        }

        private void CheckBlockedPresetStart()
        {
            PrepareInventoryCheckPour(400, 600);
            CompleteSpoonFilm();
            PlacePoolFilm();
            FillInventoryCheckFilmStock();
            int count = fluid.Count;
            Require(SheetReturnBlocked && !SelectBeadCount(2) && fluid.Count == count,
                "193-4 返却先満杯の開始が成功扱いになりました。");
        }

        private void CheckPresetOrigin()
        {
            fluid.Reset(usePresetAmount: true);
            Require(fluid.IsPresetWax && fluid.Count == fluid.BatchParticleCount,
                "193-7 試験プリセットの由来がありません。");
            fluid.Reset();
            Require(fluid.IsPresetWax, "193-7 Reset で試験由来が失われました。");
            meltingMode = false;
            fullPressAt = 0f;
            decimal before = thinSheetStock.MixedGrams;
            Require(!CanMeltUnsoldSeal, "193-7 プリセットの回収ゲートが開きました。");
            MeltUnsoldSeal();
            Require(thinSheetStock.MixedGrams == before, "193-7 プリセットが実在庫に混ざりました。");
            PrepareInventoryCheckPour(400, 600);
            CompleteSpoonFilm();
            Require(!fluid.IsPresetWax && spoonFilmStock.Count == 1,
                "193-7 実仕込みの由来または回収が変化しました。");
        }

        private void CheckUnderlayReturns()
        {
            PrepareInventoryCheckPour(400, 600);
            CompleteSpoonFilm();
            WaxSpoonFilm film = spoonFilmStock.Sheets[0];
            PlaceSpoonFilmSheet();
            FillInventoryCheckFilmStock();
            ReturnUnderlay();
            Require(densityRenderer.SpoonFilmSheet?.Film == film && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity,
                "満杯で下地を戻すと配置が消えました。");
            ResetTrial();
            Require(densityRenderer.SpoonFilmSheet?.Film == film && spoonFilmStock.Count == WaxSpoonFilmStock.Capacity,
                "満杯で未加熱の下地シートが消えました。");
            Require(spoonFilmStock.TryTake(out _), "下地返却用の空き枠を作れません。");
            ResetTrial();
            Require(!densityRenderer.HasUnderlaySheet && spoonFilmStock.Contains(film),
                "未加熱の下地を Reset で返却できません。");
            selectedInventoryFilm = film;
            PlaceSpoonFilmSheet();
            ReturnUnderlay();
            Require(!densityRenderer.HasUnderlaySheet && spoonFilmStock.Contains(film),
                "未加熱の下地をキャンセル返却できません。");
            selectedInventoryFilm = film;
            PlaceSpoonFilmSheet();
            Require(densityRenderer.SpoonFilmSheet.TryStartHeating(fluid), "下地を加熱できません。");
            ResetTrial();
            Require(!densityRenderer.HasUnderlaySheet && !spoonFilmStock.Contains(film),
                "加熱開始済みの下地が返却されました。");

            Require(thinSheetStock.TryMake(WaxParticleColor.GoldIndex, WaxThinSheetStock.MaxBeads),
                "旧ペラペラの検証在庫を作れません。");
            thinSheetColorIndex = WaxParticleColor.GoldIndex;
            PlaceThinSheet();
            Require(thinSheetStock.TryMake(WaxParticleColor.RedIndex, 2), "旧ペラペラ在庫を満杯にできません。");
            ResetTrial();
            Require(densityRenderer.ThinSheet != null && thinSheetStock.Count == WaxThinSheetStock.Capacity,
                "満杯で旧ペラペラ下地が消えました。");
            Require(thinSheetStock.TryTake(WaxParticleColor.RedIndex), "旧ペラペラの空き枠を作れません。");
            ResetTrial();
            Require(!densityRenderer.HasUnderlaySheet && thinSheetStock.Count == WaxThinSheetStock.Capacity
                && thinSheetStock.CountOf(WaxParticleColor.GoldIndex) == WaxThinSheetStock.Capacity,
                "未加熱の旧ペラペラが元の色の在庫に戻りません。");
            PlaceThinSheet();
            InstantEmbossHeatForDebug();
            TogglePress();
            ResetTrial();
            Require(!densityRenderer.HasUnderlaySheet && thinSheetStock.Count == WaxThinSheetStock.Capacity - 1,
                "押印消費済みの旧ペラペラを返却しました。");
        }
    }

    internal sealed partial class WaxFluidSimulation
    {
        // The fixture installs both the captured particle positions and the corresponding GPU
        // transition counts, without needing a physical pour to reach each exact boundary.
        internal void SetInventoryCheckPourCounts(int normal, int spilled)
        {
            pourCount.SetData(new[] { normal + spilled, normal, spilled });
            ReadPouredCount();
        }
    }
}
#endif
