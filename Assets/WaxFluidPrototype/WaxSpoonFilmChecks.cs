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

        [MenuItem("シーリングワックス/検証/個別チェック/115 注ぎの膜とシート在庫")]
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

        [MenuItem("シーリングワックス/検証/個別チェック/187A CPUマーブルの同値性")]
        public static void RunMarbleEquivalence()
        {
            foreach (object _ in RunMarbleEquivalenceCore(line => Debug.Log(line))) { }
        }

        internal static IEnumerable<object> RunMarbleEquivalenceCore(Action<string> onJudgmentLine = null,
            Func<string, float, bool> reportProgress = null)
        {
            const float tolerance = 1e-6f;
            const int rings = 18;
            const int segments = 64;
            var batch = new WaxBeadMelting();
            Require(batch.AddBatch(), "187A: マーブル検証の仕込みに失敗しました。");
            DateTime created = new(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc);
            var compositions = new[]
            {
                new Dictionary<Vector3Int, int> { { WaxParticleColor.RedUnits, 200 } },
                new Dictionary<Vector3Int, int> { { WaxParticleColor.RedUnits, 50 }, { WaxParticleColor.GoldUnits, 150 } },
                new Dictionary<Vector3Int, int>
                {
                    { WaxParticleColor.RedUnits, 40 }, { WaxParticleColor.GoldUnits, 100 },
                    { new Vector3Int(12345, 54321, 98765), 40 },
                    { WaxParticleColor.PaletteUnits(WaxParticleColor.BlackIndex), 20 }
                }
            };
            int[] seeds = { 0, 42, -187 };
            int vertexCount = 0;
            float maxError = 0f;
            for (int seedIndex = 0; seedIndex < seeds.Length; seedIndex++)
            {
                int seed = seeds[seedIndex];
                if (reportProgress?.Invoke($"マーブル seed={seed}", seedIndex / (float)seeds.Length) == true)
                    yield break;
                foreach (var composition in compositions)
                {
                    WaxSpoonFilm film = WaxSpoonFilm.TryCreate(batch, composition, seed, created);
                    Require(film != null, "187A: 検証用シートの生成に失敗しました。");
                    float[] expectedSamples = film.Colors.Length > 1 ? LegacyFilmMarbleSamples(seed) : null;
                    float[] actualSamples = film.Colors.Length > 1 ? WaxSpoonFilm.BuildMarbleSamples(seed) : null;
                    Color[] rankColors = actualSamples != null
                        ? WaxSpoonFilm.BuildMarbleRankColors(film, actualSamples.Length) : null;
                    if (expectedSamples != null)
                    {
                        Require(expectedSamples.Length == actualSamples.Length, "187A: マーブルの標本数が変わりました。");
                        for (int i = 0; i < expectedSamples.Length; i++)
                            Require(expectedSamples[i] == actualSamples[i], "187A: マーブルの標本値が変わりました。");
                    }

                    // Sample the same normalized vertex grid as WaxMeltingStage.SetFilm, including its center.
                    for (int ring = 0; ring <= rings; ring++)
                    for (int segment = 0; segment < (ring == 0 ? 1 : segments); segment++)
                    {
                        float angle = segment * 2f * Mathf.PI / segments;
                        float x = WaxFluidSimulation.SpoonRadius * ring / rings * Mathf.Cos(angle) / WaxFluidSimulation.SpoonRadius;
                        float z = WaxFluidSimulation.SpoonRadius * ring / rings * Mathf.Sin(angle) / WaxFluidSimulation.SpoonRadius;
                        Color expected = LegacyFilmVertexColor(film, x, z, expectedSamples);
                        Color actual = WaxSpoonFilm.SampleMarbleLinearColor(film, x, z, actualSamples);
                        Color cached = WaxSpoonFilm.SampleMarbleLinearColor(film, x, z, actualSamples, rankColors);
                        if (!cached.Equals(actual))
                            Require(false, $"187B: アイコン色キャッシュが変化しました（seed={seed}, 色数={film.Colors.Length}, "
                                + $"ring={ring}, segment={segment}, x={x:G9}, z={z:G9}）。\n"
                                + DescribeIconColorMismatch(film, x, z, actualSamples, rankColors, actual, cached));
                        float redError = Mathf.Abs(expected.r - actual.r);
                        float greenError = Mathf.Abs(expected.g - actual.g);
                        float blueError = Mathf.Abs(expected.b - actual.b);
                        float alphaError = Mathf.Abs(expected.a - actual.a);
                        float error = Mathf.Max(redError, greenError, blueError, alphaError);
                        Require(redError <= tolerance && greenError <= tolerance
                            && blueError <= tolerance && alphaError <= tolerance,
                            $"187A: 頂点色が変わりました（seed={seed}, 色数={film.Colors.Length}, ring={ring}, segment={segment}, error={error:G9}）。");
                        maxError = Mathf.Max(maxError, error);
                        vertexCount++;
                    }
                }
                yield return null;
            }
            onJudgmentLine?.Invoke($"PASS 187A CPUマーブル: {vertexCount}頂点の色が一致（最大誤差 {maxError:G9}、許容誤差 {tolerance:G9}）");
        }

        // 項目220 で柄の仕様変更に合わせて再凍結。187A・187B の比較用に独立した計算を保持する。
        private readonly struct LegacyFilmMarbleParameters
        {
            public readonly float Phase;
            public readonly float Cos;
            public readonly float Sin;
            public readonly float FreqScale;
            public readonly float WarpScale;

            public LegacyFilmMarbleParameters(int seed)
            {
                Phase = unchecked((uint)seed * 0x9e3779b9u) / (float)uint.MaxValue * 2f * Mathf.PI;
                float u0 = WaxSheetSizes.NormalizeSeed(seed) / 100f;
                float angle = Frac(u0 * 5.399f) * Mathf.PI;
                Cos = Mathf.Cos(angle);
                Sin = Mathf.Sin(angle);
                FreqScale = Mathf.Lerp(0.6f, 1.4f, Frac(u0 * 3.771f));
                WarpScale = Mathf.Lerp(0.5f, 1.6f, Frac(u0 * 7.913f));
            }

            private static float Frac(float value) => value - Mathf.Floor(value);
        }

        private static float LegacyFilmMarbleValue(float x, float z, LegacyFilmMarbleParameters parameters)
        {
            float phase = parameters.Phase;
            float xr = parameters.Cos * x - parameters.Sin * z;
            float zr = parameters.Sin * x + parameters.Cos * z;
            float warp = parameters.WarpScale * (0.18f * Mathf.Sin(7f * zr + phase)
                + 0.07f * Mathf.Sin(11f * zr - 3f * xr + 1.7f * phase));
            return Mathf.Sin(parameters.FreqScale * 8f * (xr + warp) + phase)
                + 0.22f * Mathf.Sin(5f * zr + 4f * xr - 0.6f * phase);
        }

        private static float[] LegacyFilmMarbleSamples(int seed)
        {
            const int grid = 64;
            var parameters = new LegacyFilmMarbleParameters(seed);
            var samples = new List<float>();
            for (int row = 0; row < grid; row++)
            for (int column = 0; column < grid; column++)
            {
                float x = (column + 0.5f) * 2f / grid - 1f;
                float z = (row + 0.5f) * 2f / grid - 1f;
                if (x * x + z * z <= 1f) samples.Add(LegacyFilmMarbleValue(x, z, parameters));
            }
            samples.Sort();
            return samples.ToArray();
        }

        private static Color LegacyFilmVertexColor(WaxSpoonFilm film, float x, float z, float[] samples)
        {
            Color color = WaxParticleColor.ToColor(film.Colors[0].Units);
            if (samples == null) return color;
            var parameters = new LegacyFilmMarbleParameters(film.MarbleSeed);
            float value = LegacyFilmMarbleValue(x, z, parameters);
            int rank = Array.BinarySearch(samples, value);
            if (rank < 0) rank = ~rank;
            float fraction = rank / (float)samples.Length;
            float boundary = 0f;
            const float blendHalfWidth = 0.015f;
            for (int i = 0; i < film.Colors.Length - 1; i++)
            {
                boundary += film.Colors[i].Fraction;
                float blend = LegacySmoothstep01((fraction - boundary + blendHalfWidth) / (2f * blendHalfWidth));
                color = Color.Lerp(color, WaxParticleColor.ToColor(film.Colors[i + 1].Units), blend);
            }
            return color;
        }

        private static float LegacySmoothstep01(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        [MenuItem("シーリングワックス/検証/個別チェック/192 シートの全色保持")]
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
                bool captured = fluid.CapturePouredWax(out int capturedResidue, out var capturedColors);
                ReportCapturedColors(colorCount, expected, capturedColors, onJudgmentLine);
                Require(captured && capturedResidue == residueCount && capturedColors.Count == colorCount,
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

            float[] samples = WaxSpoonFilm.BuildMarbleSamples(maximum.MarbleSeed);
            Color[] rankColors = WaxSpoonFilm.BuildMarbleRankColors(maximum, samples.Length);
            // Include the icon rim beyond the sampling disk. Compare to the old
            // per-sample full color scan at the maximum supported composition size.
            var mismatches = new List<string>();
            float maxComponentError = 0f;
            for (int row = 0; row < 8; row++)
            for (int column = 0; column < 8; column++)
            {
                float x = -1.1f + column * 2.2f / 7f;
                float z = -1.1f + row * 2.2f / 7f;
                Color expected = WaxSpoonFilm.SampleMarbleLinearColor(maximum, x, z, samples);
                Color cached = WaxSpoonFilm.SampleMarbleLinearColor(maximum, x, z, samples, rankColors);
                if (cached.Equals(expected)) continue;
                maxComponentError = Mathf.Max(maxComponentError, Mathf.Abs(cached.r - expected.r),
                    Mathf.Abs(cached.g - expected.g), Mathf.Abs(cached.b - expected.b), Mathf.Abs(cached.a - expected.a));
                mismatches.Add($"row={row}, column={column}, x={x:G9}, z={z:G9}\n"
                    + DescribeIconColorMismatch(maximum, x, z, samples, rankColors, expected, cached));
            }
            if (mismatches.Count > 0)
                Require(false, $"187B: 最大色数のアイコン色が変化しました（不一致={mismatches.Count}/64, "
                    + $"最大成分差={maxComponentError:G9}）。\n" + string.Join("\n", mismatches));
            onJudgmentLine?.Invoke($"PASS 187B Fine 最大 {maxResidue} 色: アイコン色キャッシュ64点同値");
        }

        private static string DescribeIconColorMismatch(WaxSpoonFilm film, float x, float z, float[] samples,
            Color[] rankColors, Color direct, Color cached)
        {
            string colors = $"非キャッシュ RGBA={DescribeRgba(direct)}\nキャッシュ RGBA={DescribeRgba(cached)}";
            if (samples == null) return colors;

            // 製品側の戻り値は色のみ。中間値は検証側で再計算し、実測色との一致も記録する。
            float value = LegacyFilmMarbleValue(x, z, new LegacyFilmMarbleParameters(film.MarbleSeed));
            int rank = Array.BinarySearch(samples, value);
            if (rank < 0) rank = ~rank;
            int sampleCount = samples.Length;
            float directFraction = rank / (float)sampleCount;
            float directBoundary = 0f;
            float cacheBoundary = 0f;
            int firstBlendRank = 0;
            int firstUnassignedRank = 0;
            const float blendHalfWidth = 0.015f;
            Color directColor = WaxParticleColor.ToColor(film.Colors[0].Units);
            Color cacheColor = directColor;
            var steps = new List<string>();
            bool foundDifference = false;
            for (int i = 0; i < film.Colors.Length - 1; i++)
            {
                Color nextColor = WaxParticleColor.ToColor(film.Colors[i + 1].Units);
                directBoundary += film.Colors[i].Fraction;
                float directT = Mathf.Clamp01((directFraction - directBoundary + blendHalfWidth) / (2f * blendHalfWidth));
                float directBlend = directT * directT * (3f - 2f * directT);
                directColor = Color.Lerp(directColor, nextColor, directBlend);

                // キャッシュの両端の探索を再現し、対象 rank の色だけを追う。
                cacheBoundary += film.Colors[i].Fraction;
                int previousBlendRank = firstBlendRank;
                int previousUnassignedRank = firstUnassignedRank;
                while (firstUnassignedRank <= sampleCount)
                {
                    float fraction = firstUnassignedRank / (float)sampleCount;
                    if (Mathf.Clamp01((fraction - cacheBoundary + blendHalfWidth) / (2f * blendHalfWidth)) >= 1f) break;
                    firstUnassignedRank++;
                }
                while (firstBlendRank < firstUnassignedRank)
                {
                    float fraction = firstBlendRank / (float)sampleCount;
                    if (Mathf.Clamp01((fraction - cacheBoundary + blendHalfWidth) / (2f * blendHalfWidth)) > 0f) break;
                    firstBlendRank++;
                }
                float cacheFraction = rank / (float)sampleCount;
                float cacheT = Mathf.Clamp01((cacheFraction - cacheBoundary + blendHalfWidth) / (2f * blendHalfWidth));
                float cacheBlend = cacheT * cacheT * (3f - 2f * cacheT);
                bool saturated = rank >= firstUnassignedRank;
                bool blending = rank >= firstBlendRank && !saturated;
                if (saturated) cacheColor = Color.Lerp(cacheColor, nextColor, 1f);
                else if (blending) cacheColor = Color.Lerp(cacheColor, nextColor, cacheBlend);

                // 最大色数でもログを絞り、区間の切替点と最初に差が出た境界を残す。
                bool difference = !foundDifference && (directT != cacheT || directBlend != cacheBlend
                    || !directColor.Equals(cacheColor) || saturated != (directT == 1f)
                    || blending != (directT > 0f && directT < 1f));
                if (i == 0 || i == film.Colors.Length - 2 || difference
                    || (previousUnassignedRank <= rank && rank < firstUnassignedRank)
                    || (previousBlendRank <= rank && rank < firstBlendRank))
                {
                    string operation = saturated ? "飽和" : blending ? "補間" : "省略";
                    steps.Add($"i={i} {(difference ? "初回差分 " : "")}非キャッシュ boundary={directBoundary:G9}, "
                        + $"fraction={directFraction:G9}, t={directT:G9}, blend={directBlend:G9}\n"
                        + $"キャッシュ boundary={cacheBoundary:G9}, fraction={cacheFraction:G9}, t={cacheT:G9}, "
                        + $"blend={cacheBlend:G9}, 補間範囲=[{firstBlendRank},{firstUnassignedRank}), 処理={operation}");
                }
                foundDifference |= difference;
            }
            return colors + $"\n再計算 rank={rank}/{sampleCount}, キャッシュ参照色一致={rankColors[rank].Equals(cached)}, "
                + $"再計算色一致（非キャッシュ={directColor.Equals(direct)}, キャッシュ={cacheColor.Equals(cached)}）\n"
                + string.Join("\n", steps);
        }

        private static string DescribeRgba(Color color)
            => $"({color.r:G9}, {color.g:G9}, {color.b:G9}, {color.a:G9}) "
                + $"bits=({Float32Bits(color.r)}, {Float32Bits(color.g)}, {Float32Bits(color.b)}, {Float32Bits(color.a)})";

        private static void ReportCapturedColors(int colorCount, Dictionary<Vector3Int, int> expected,
            Dictionary<Vector3Int, int> capturedColors, Action<string> onJudgmentLine)
        {
            var differences = new List<string>();
            foreach (var pair in expected)
            {
                if (!capturedColors.TryGetValue(pair.Key, out int count))
                    differences.Add($"RGB={pair.Key} 期待={pair.Value} 捕捉=なし");
                else if (count != pair.Value)
                    differences.Add($"RGB={pair.Key} 期待={pair.Value} 捕捉={count}");
            }
            foreach (var pair in capturedColors)
            {
                if (!expected.ContainsKey(pair.Key))
                    differences.Add($"RGB={pair.Key} 期待=なし 捕捉={pair.Value}");
            }
            string result = differences.Count == 0 ? "一致" : $"不一致 {string.Join(", ", differences)}";
            string line = $"[192 前段照合] {colorCount}色: 整数RGBヒストグラム {result}";
            if (onJudgmentLine != null) onJudgmentLine(line);
            else Debug.Log(line);
        }

        private static string Float32Bits(float value) => $"0x{BitConverter.ToInt32(BitConverter.GetBytes(value), 0):X8}";

        private static void CheckRecordedAndPlacedColors(WaxSpoonFilm film,
            Dictionary<Vector3Int, int> expected, int residueCount)
        {
            Require(film != null && film.ResidueParticleCount == residueCount && film.Colors.Length == expected.Count,
                "192: シートに記録された残量・色数が一致しません。");
            var remaining = new Dictionary<Vector3Int, int>(expected);
            foreach (WaxSpoonFilmColor part in film.Colors)
            {
                if (!remaining.TryGetValue(part.Units, out int count))
                    Require(false, $"192: 記録されたRGBが残量と一致しません。RGB={part.Units}");
                // 記録値は float32 として正しい（失敗時のビット記録で両辺一致を確認済み 2026-12-23）。
                // インラインの == は実機 Mono で高精度のまま評価され、float32 に丸めた値と一致しないことがあるため、
                // ビットパターン同士で比較する。
                if (Float32Bits(part.Fraction) != Float32Bits(count / (float)residueCount))
                    Require(false, $"192: 記録された比率が残量と一致しません。RGB={part.Units}, "
                        + $"count={count}, residueCount={residueCount}, "
                        + $"actualBits={Float32Bits(part.Fraction)}, expectedBits={Float32Bits(count / (float)residueCount)}");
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
                    if (!remaining.TryGetValue(units, out int count))
                        Require(false, $"192: 配置への転送でRGBが欠落・変化しました。RGB={units}");
                    if (!(part.w > start && Mathf.Abs(part.w - start - count / (float)residueCount) < 1e-6f))
                        Require(false, $"192: 配置への転送で比率が欠落・変化しました。RGB={units}, "
                            + $"count={count}, residueCount={residueCount}, "
                            + $"actualBits={Float32Bits(part.w - start)}, expectedBits={Float32Bits(count / (float)residueCount)}");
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
                    // Compare bit patterns: on the real machine Mono evaluates the
                    // compound float expression at higher precision than the stored
                    // float32 boundaries, so an inline == fails on identical bits
                    // (same failure family as the fraction comparison, item 201).
                    Require(expected.Count == 1 ? data.MarbleA == Vector4.zero
                        : Float32Bits(data.MarbleA.w) == Float32Bits(sorted[0].Fraction / total)
                        && Float32Bits(data.MarbleB.w)
                            == Float32Bits(sorted[0].Fraction / total + sorted[1].Fraction / total),
                        "192: 単色・2〜3色の従来マーブル境界が変化しました。");
                }
            }
        }
    }
}
#endif
