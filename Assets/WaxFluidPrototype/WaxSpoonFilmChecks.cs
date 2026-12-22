#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    public static class WaxSpoonFilmChecks
    {
        [MenuItem("シーリングワックス/検証/115 注ぎの膜とシート在庫")]
        public static void Run()
        {
            var batch = new WaxBeadMelting();
            DateTime created = new(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);
            Require(WaxSpoonFilm.TryCreate(batch, 100, 42, created) == null,
                "仕込み前に膜が生成されました。");
            Require(batch.AddBatch(), "膜検証の仕込みに失敗しました。");

            // 暫定残量帯（項目185）: <40 なし / 40–149 小 / 150–399 中 / 400+ 大
            Require(WaxSpoonFilm.TryCreate(batch, 0, 42, created) == null
                && WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.MinResidueParticles - 1, 42, created) == null,
                "残量下限未満で膜が生成されました。");

            WaxSpoonFilm smallLow = WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.MinResidueParticles, 43, created);
            WaxSpoonFilm smallHigh = WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.MediumSizeMinParticles - 1, 44, created);
            WaxSpoonFilm mediumLow = WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.MediumSizeMinParticles, 45, created);
            WaxSpoonFilm mediumHigh = WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.LargeSizeMinParticles - 1, 46, created);
            WaxSpoonFilm large = WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.LargeSizeMinParticles, 47, created);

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
                WaxSpoonFilm standardFilm = WaxSpoonFilm.TryCreate(batch, standardCount, 51, created);
                WaxSpoonFilm fineFilm = WaxSpoonFilm.TryCreate(fineBatch, fineCount, 51, created);
                Require(standardFilm?.Size == fineFilm?.Size,
                    $"同質量の Standard {standardCount} 粒子と Fine {fineCount} 粒子でサイズが異なります。");
            }

            // Fine の中サイズ下限は Standard 150 粒子と等価な粒数を切り上げた 507。
            // 丸めで閾値をまたがないことも確認する。
            Require(WaxSpoonFilm.TryCreate(fineBatch, 134, 52, created) == null
                && WaxSpoonFilm.TryCreate(fineBatch, 135, 52, created)?.Size == WaxSheetSize.Small
                && WaxSpoonFilm.TryCreate(fineBatch, 506, 52, created)?.Size == WaxSheetSize.Small
                && WaxSpoonFilm.TryCreate(fineBatch, 507, 52, created)?.Size == WaxSheetSize.Medium
                && WaxSpoonFilm.TryCreate(fineBatch, 1349, 52, created)?.Size == WaxSheetSize.Medium
                && WaxSpoonFilm.TryCreate(fineBatch, 1350, 52, created)?.Size == WaxSheetSize.Large,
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
                && Mathf.Approximately(redFraction, 0.4f) && Mathf.Approximately(goldFraction, 0.6f),
                $"膜の色構成が投入比率と一致しません（red={redFraction:F3}, gold={goldFraction:F3}）。");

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
                WaxSpoonFilm film = WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.MediumSizeMinParticles + i, 100 + i, created);
                Require(fullStock.TryAdd(film), $"在庫上限内の {i + 1} 枚目が追加できません。");
            }
            Require(fullStock.Count == WaxSpoonFilmStock.Capacity
                && !fullStock.TryAdd(WaxSpoonFilm.TryCreate(batch, WaxSpoonFilm.LargeSizeMinParticles, 200, created)),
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
    }
}
#endif
