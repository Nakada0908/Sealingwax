#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxModelEncyclopediaChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("図鑑の検索・絞り込み", 0f) == true) yield break;

            var encyclopedia = new WaxModelEncyclopedia();
            encyclopedia.Filter("万華鏡", null);
            Require(encyclopedia.Results.Select(entry => entry.Number).SequenceEqual(Enumerable.Range(304, 6)),
                "320 万華鏡の検索結果が304～309番と一致しません。");
            encyclopedia.Filter("万華鏡", WaxModelCategory.Furnace);
            Require(encyclopedia.Results.Count == 1 && encyclopedia.Results[0].Number == 304,
                "320 万華鏡と炉の絞り込み結果が304番と一致しません。");
            encyclopedia.Select(304);
            Require(encyclopedia.Selected == WaxModelCatalog.Find(304), "320 選択した詳細が304番と一致しません。");
            encyclopedia.Filter("", WaxModelCategory.Furnace);
            Require(encyclopedia.Results.Count == 136 && encyclopedia.Results.All(entry =>
                entry.Category == WaxModelCategory.Furnace), "320 炉の検索結果が136件と一致しません。");
            encyclopedia.Filter("", null);
            Require(encyclopedia.Results.Count == 494 && encyclopedia.Results.SequenceEqual(WaxModelCatalog.All),
                "320 空検索の結果が全494件と一致しません。");
            encyclopedia.Filter("橋脚", null);
            Require(encyclopedia.Results.Count == 1 && encyclopedia.Results[0].Number == 1 &&
                encyclopedia.Selected == null, "320 ピース名の部分一致または選択解除が不正です。");
            encyclopedia.Filter("航海", null);
            Require(encyclopedia.Results.Select(entry => entry.Number).OrderBy(number => number)
                .SequenceEqual(Enumerable.Range(96, 6)),
                "320 シリーズ名とピース名に一致する99番が重複しているか、検索結果が不正です。");
            onJudgmentLine?.Invoke("PASS 320 空検索494件・万華鏡6件・炉136件・併用304番・部分一致・詳細選択");

            var all = WaxModelCatalog.All;
            for (int i = 0; i < all.Count; i++)
            {
                if (i % 20 == 0)
                {
                    if (reportProgress?.Invoke("図鑑のサムネイル", (float)i / all.Count) == true) yield break;
                    yield return null;
                }
                int number = all[i].Number;
                Require(WaxModelCatalog.LoadThumbnail(number) != null, $"320 {number}番のサムネイルが見つかりません。");
            }
            onJudgmentLine?.Invoke("PASS 320 サムネイル全494件のResources.Load");
        }
    }
}
#endif
