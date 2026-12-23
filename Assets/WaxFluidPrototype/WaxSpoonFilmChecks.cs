#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonFilmChecks
    {
        internal static WaxSpoonFilm CreateFixtureFilm(WaxBeadMelting batch, int residueCount, int seed, DateTime created)
        {
            var colors = new Dictionary<Vector3Int, int>();
            int red = residueCount / 4;
            if (red > 0) colors.Add(WaxParticleColor.RedUnits, red);
            if (residueCount > red) colors.Add(WaxParticleColor.GoldUnits, residueCount - red);
            return WaxSpoonFilm.TryCreate(batch, colors, seed, created);
        }

        [MenuItem("シーリングワックス/検証/115 注ぎの膜とシート在庫")]
        public static void Run()
        {
            var batch = new WaxBeadMelting();
            DateTime created = new(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            Require(CreateFixtureFilm(batch, 100, 42, created) == null,
                "仕込み前に膜が生成されました。");
            Require(batch.AddBatch(), "膜検証の仕込みに失敗しました。");

            // 暫定残量帯（項目185）: <40 なし / 40–149 小 / 150–399 中 / 400+ 大
            Require(CreateFixtureFilm(batch, 0, 42, created) == null
                && CreateFixtureFilm(batch, WaxSpoonFilm.MinResidueParticles - 1, 42, created) == null,
                "残量下限未満で膜が生成されました。");

            WaxSpoonFilm smallLow = CreateFixtureFilm(batch, WaxSpoonFilm.MinResidueParticles, 43, created);
            WaxSpoonFilm smallHigh = CreateFixtureFilm(batch, WaxSpoonFilm.MediumSizeMinParticles - 1, 44, created);
            WaxSpoonFilm mediumLow = CreateFixtureFilm(batch, WaxSpoonFilm.MediumSizeMinParticles, 45, created);
            WaxSpoonFilm mediumHigh = CreateFixtureFilm(batch, WaxSpoonFilm.LargeSizeMinParticles - 1, 46, created);
            WaxSpoonFilm large = CreateFixtureFilm(batch, WaxSpoonFilm.LargeSizeMinParticles, 47, created);

            Require(smallLow != null && smallLow.Size == WaxSheetSize.Small
                && smallLow.ResidueParticleCount == WaxSpoonFilm.MinResidueParticles,
                "残量下限で小シートが生成されませんでした。");
            Require(smallHigh != null && smallHigh.Size == WaxSheetSize.Small,
                "小サイズ上限の判定が一致しません。");
            Require(mediumLow != null && mediumLow.Size == WaxSheetSize.Medium,
                "中サイズ下限の判定が一致しません。");
            Require(mediumHigh != null && mediumHigh.Size == WaxSheetSize.Medium,
                "中サイズ上限の判定が一致しません。");
            Require(large != null && large.Size == WaxSheetSize.Large
                && large.ResidueParticleCount == WaxSpoonFilm.LargeSizeMinParticles,
                "大サイズ下限の判定が一致しません。");

            // 8 Standard 粒子 = 27 Fine 粒子で同質量。全サイズ帯と境界の両側を確認する。
            var fineBatch = new WaxBeadMelting(WaxBeadMelting.FineParticlesPerBead);
            Require(fineBatch.AddBatch(), "Fine の膜検証の仕込みに失敗しました。");
            foreach (int standardCount in new[] { 32, 40, 144, 152, 392, 400 })
            {
                int fineCount = standardCount * fineBatch.PortionsPerBead / batch.PortionsPerBead;
                WaxSpoonFilm standardFilm = CreateFixtureFilm(batch, standardCount, 51, created);
                WaxSpoonFilm fineFilm = CreateFixtureFilm(fineBatch, fineCount, 51, created);
                Require(standardFilm?.Size == fineFilm?.Size,
                    $"同質量の Standard {standardCount} 粒子と Fine {fineCount} 粒子でサイズが異なります。");
            }

            // Fine の中サイズ下限は Standard 150 粒子と等価な粒数を切り上げた 507。
            // 丸めで閾値をまたがないことも確認する。
            Require(CreateFixtureFilm(fineBatch, 134, 52, created) == null
                && CreateFixtureFilm(fineBatch, 135, 52, created)?.Size == WaxSheetSize.Small
                && CreateFixtureFilm(fineBatch, 506, 52, created)?.Size == WaxSheetSize.Small
                && CreateFixtureFilm(fineBatch, 507, 52, created)?.Size == WaxSheetSize.Medium
                && CreateFixtureFilm(fineBatch, 1349, 52, created)?.Size == WaxSheetSize.Medium
                && CreateFixtureFilm(fineBatch, 1350, 52, created)?.Size == WaxSheetSize.Large,
                "Fine で残量閾値の直前・直後が一致しません。");

            Require(smallLow.CreatedAtUtc == created, "膜の生成時刻が一致しません。");
            Require(smallLow.MarbleSeed == 43, "膜のシードが一致しません。");

            float totalFraction = 0f;
            float redFraction = 0f;
            float goldFraction = 0f;
            foreach (WaxSpoonFilmColor color in smallLow.Colors)
            {
                totalFraction += color.Fraction;
                if (color.Units == WaxParticleColor.RedUnits) redFraction += color.Fraction;
                if (color.Units == WaxParticleColor.GoldUnits) goldFraction += color.Fraction;
            }
            Require(smallLow.Colors.Length == 2 && Mathf.Approximately(totalFraction, 1f)
                && Mathf.Approximately(redFraction, 0.25f) && Mathf.Approximately(goldFraction, 0.75f),
                $"膜の色構成が残量比率と一致しません（red={redFraction:F3}, gold={goldFraction:F3}）。");

            var stock = new WaxSpoonFilmStock();
            Require(stock.TryAdd(smallLow) && stock.TryAdd(mediumLow) && stock.TryAdd(large) && stock.Count == 3,
                "生成したシートを在庫に追加できません。");
            Require(stock.TryTake(mediumLow) && stock.Count == 2 && !stock.Contains(mediumLow),
                "指定したシートを在庫から取り出せません。");
            Require(stock.TryReturn(mediumLow) && stock.Count == 3 && ReferenceEquals(stock.Sheets[0], mediumLow),
                "シートを在庫へ戻せません。");

            var fullStock = new WaxSpoonFilmStock();
            for (int i = 0; i < WaxSpoonFilmStock.Capacity; i++)
            {
                WaxSpoonFilm film = CreateFixtureFilm(batch, WaxSpoonFilm.MediumSizeMinParticles + i, 100 + i, created);
                Require(fullStock.TryAdd(film), $"在庫上限内の {i + 1} 枚目が追加できません。");
            }
            Require(fullStock.Count == WaxSpoonFilmStock.Capacity
                && !fullStock.TryAdd(CreateFixtureFilm(batch, WaxSpoonFilm.LargeSizeMinParticles, 200, created)),
                "シート在庫上限 10 枚を超えて追加できました。");

            var waxStock = new WaxKindStock(20);
            Require(waxStock.CanConsume(WaxKind.Runny, 5) && !waxStock.CanConsume(WaxKind.Runny, 21),
                "所持蝋を超える仕込みを許可しました。");
            waxStock.Consume(WaxKind.Runny, 5);
            Require(waxStock.CountOf(WaxKind.Runny) == 15 && waxStock.CountOf(WaxKind.Tenacious) == 20,
                "所持蝋スタックの消費計算が一致しません。");
            waxStock.Consume(WaxKind.Runny, 99);
            Require(waxStock.CountOf(WaxKind.Runny) == 0 && !waxStock.CanConsume(WaxKind.Runny, 1),
                "所持蝋が尽きた後の仕込みを禁止できません。");

            Debug.Log("[115] PASS 残量連動のシート生成（暫定帯 40/150/400）、色構成、在庫上限10枚・指定取り出し・所持蝋スタック");
        }

        [MenuItem("シーリングワックス/検証/192 シートの全色保持")]
        public static void RunAllColors()
        {
            foreach (object _ in RunAllColorsCore(line => Debug.Log(line))) { }
        }

        internal static IEnumerable<object> RunAllColorsCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            Require(SystemInfo.supportsComputeShaders, "192: Compute Shader 対応環境が必要です。");
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "192: 流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            var batch = new WaxBeadMelting();
            Require(batch.AddBatch(), "192: 検証用の仕込みに失敗しました。");
            for (int colorCount = 1; colorCount <= WaxParticleColor.PaletteCount; colorCount++)
            {
                if (reportProgress?.Invoke($"{colorCount}色の残量と配置", (colorCount - 1f) / (WaxParticleColor.PaletteCount + 1)) == true)
                    yield break;
                fluid.ResetMelting();
                var expected = new Dictionary<Vector3Int, int>();
                var positions = new List<Vector4>();
                var colors = new List<Vector3Int>();
                for (int i = 0; i < colorCount; i++)
                {
                    // Include an actual non-palette RGB value, as produced by diffusion.
                    Vector3Int units = i == colorCount - 1 ? new Vector3Int(12345, 54321, 98765) : WaxParticleColor.PaletteUnits(i);
                    int count = 40 + 7 * i;
                    expected.Add(units, count);
                    for (int j = 0; j < count; j++)
                    {
                        positions.Add(new Vector4(0f, WaxFluidSimulation.SpoonBaseHeight + 1f, 0f, j % 2 == 0 ? 0f : -1f));
                        colors.Add(units);
                    }
                }
                int residueCount = colors.Count;
                // Separate tray pour, tray spill, outside-tray drop and retired particle.
                foreach (float state in new[] { 1f, 2f, WaxFluidSimulation.OutsideTrayParticle, WaxFluidSimulation.DiscardedParticle })
                {
                    positions.Add(new Vector4(2f, fluid.CollisionRadius, 0f, state));
                    colors.Add(WaxParticleColor.PaletteUnits(WaxParticleColor.BlackIndex));
                }
                Require(fluid.TryAppendParticles(positions.ToArray(), positions.Count, colors.ToArray()),
                    "192: 検証用残量の準備に失敗しました。");
                fluid.SetInventoryCheckPourCounts(1, 1);
                Require(fluid.CapturePouredWax(out int capturedResidue, out var capturedColors)
                    && capturedResidue == residueCount && capturedColors.Count == colorCount,
                    "192: 残量の抽出で流出済み粒子が混入したか、残量が欠落しました。");
                WaxSpoonFilm film = WaxSpoonFilm.TryCreate(batch, capturedColors, 192, DateTime.UtcNow);
                CheckRecordedAndPlacedColors(film, expected, residueCount);
                onJudgmentLine?.Invoke($"PASS {colorCount}色: 実残量＝記録＝下地・池膜の描画色と比率");
                yield return null;
            }

            // A normal Fine batch can contain eight beads × 3375 particles, with at least
            // one poured particle. RGB exchange permits a different color on each remainder.
            var fineBatch = new WaxBeadMelting(WaxBeadMelting.FineParticlesPerBead);
            Require(fineBatch.AddBatch(paletteIndices: new int[WaxBeadMelting.MaximumBeads]), "192: Fine 仕込みに失敗しました。");
            int maxResidue = fineBatch.BatchParticleCount - 1;
            if (reportProgress?.Invoke($"Fine 最大 {maxResidue} 色の転送", 0.95f) == true) yield break;
            var distinct = new Dictionary<Vector3Int, int>(maxResidue);
            for (int i = 0; i < maxResidue; i++) distinct.Add(new Vector3Int(i, i * 2, i * 3), 1);
            WaxSpoonFilm maximum = WaxSpoonFilm.TryCreate(fineBatch, distinct, 192, DateTime.UtcNow);
            CheckRecordedAndPlacedColors(maximum, distinct, maxResidue);
            onJudgmentLine?.Invoke($"PASS Fine 最大 {maxResidue} 色: 全色・全比率を配置まで保持");
        }

        private static void CheckRecordedAndPlacedColors(WaxSpoonFilm film,
            Dictionary<Vector3Int, int> expected, int residueCount)
        {
            Require(film != null && film.ResidueParticleCount == residueCount && film.Colors.Length == expected.Count,
                "192: シートに記録された残量・色数が一致しません。");
            var remaining = new Dictionary<Vector3Int, int>(expected);
            foreach (WaxSpoonFilmColor part in film.Colors)
            {
                Require(remaining.TryGetValue(part.Units, out int count)
                    && part.Fraction == count / (float)residueCount, "192: 記録されたRGBまたは比率が残量と一致しません。");
                remaining.Remove(part.Units);
            }
            var underlay = new WaxSpoonFilmPlacement(film, 0f, WaxThinSheetPlacement.DefaultThickness,
                WaxThinSheetPlacement.DefaultHeatingSeconds);
            var pool = new WaxPoolFilmPlacement(film);
            foreach (WaxThinSheetShaderData data in new[] { underlay.ShaderData, pool.ShaderData })
            {
                Require(data.MarbleColorCount == expected.Count && data.Contour.w == WaxSheetSizes.NormalizeSeed(film.MarbleSeed),
                    "192: 配置用の色数・シードが記録と一致しません。");
                remaining = new Dictionary<Vector3Int, int>(expected);
                float start = 0f;
                foreach (Vector4 part in data.MarbleColors)
                {
                    var units = WaxParticleColor.ToUnits(new Color(part.x, part.y, part.z));
                    Require(remaining.TryGetValue(units, out int count) && part.w > start
                        && Mathf.Abs(part.w - start - count / (float)residueCount) < 1e-6f,
                        "192: 配置への転送でRGBまたは比率が欠落・変化しました。");
                    remaining.Remove(units);
                    start = part.w;
                }
                Require(remaining.Count == 0 && Mathf.Abs(start - 1f) < 1e-6f,
                    "192: 配置への転送で色が欠落したか、比率合計が1になりません。");

                if (expected.Count <= 3)
                {
                    // The legacy shader's thresholds were the first ratio and the sum of the first two.
                    var sorted = (WaxSpoonFilmColor[])film.Colors.Clone();
                    Array.Sort(sorted, static (left, right) => right.Fraction.CompareTo(left.Fraction));
                    float total = 0f;
                    foreach (WaxSpoonFilmColor part in sorted) total += part.Fraction;
                    Require(expected.Count == 1 ? data.MarbleA == Vector4.zero
                        : data.MarbleA.w == sorted[0].Fraction / total
                        && data.MarbleB.w == sorted[0].Fraction / total + sorted[1].Fraction / total,
                        "192: 単色・2〜3色の従来マーブル境界が変化しました。");
                }
            }
        }
    }
}
#endif
