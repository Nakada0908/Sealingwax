#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxModelCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("モデルカタログ", 0f) == true) yield break;

            var all = WaxModelCatalog.All;
            Require(all.Count == 494, $"319 カタログ件数が不一致です。実際の件数は {all.Count} 件です。");
            Require(all.Select(entry => entry.Number).Distinct().Count() == all.Count,
                "319 モデル番号が重複しています。");
            Require(WaxModelCatalog.Find(27) == null, "319 欠番 27 が含まれています。");
            onJudgmentLine?.Invoke("PASS 319 カタログ読み込み・494件・番号重複なし・欠番27なし");

            var matches = WaxModelCatalog.SearchSeries("万華鏡");
            Require(matches.Select(entry => entry.Number).OrderBy(number => number)
                .SequenceEqual(Enumerable.Range(304, 6)), "319 万華鏡の検索結果が304～309番と一致しません。");
            Require(WaxModelCatalog.SearchSeries("").SequenceEqual(all) &&
                WaxModelCatalog.SearchName("").SequenceEqual(all), "319 空文字列の検索結果が全件と一致しません。");
            var knight = WaxModelCatalog.Find(429);
            Require(knight != null && knight.Series == "騎士甲冑" && knight.Category == WaxModelCategory.Head,
                "319 429番が騎士甲冑のヘッドと一致しません。");
            onJudgmentLine?.Invoke("PASS 319 万華鏡304～309番・空文字列検索・騎士甲冑のヘッド429番");

            CheckCount(WaxModelCategory.Furnace, 110);
            CheckCount(WaxModelCategory.Spoon, 81);
            CheckCount(WaxModelCategory.Handle, 83);
            CheckCount(WaxModelCategory.Head, 81);
            CheckCount(WaxModelCategory.Mat, 78);
            CheckCount(WaxModelCategory.Spatula, 2);
            CheckCount(WaxModelCategory.Mould, 1);
            CheckCount(WaxModelCategory.Other, 58);
            onJudgmentLine?.Invoke("PASS 319 全8カテゴリの件数が原簿と一致");
        }

        private static void CheckCount(WaxModelCategory category, int expected)
        {
            int count = WaxModelCatalog.ByCategory(category).Count;
            Require(count == expected,
                $"319 {WaxModelCatalog.CategoryLabel(category)} の件数が不一致です。期待値 {expected} 件、実際 {count} 件。");
        }
    }
}
#endif
