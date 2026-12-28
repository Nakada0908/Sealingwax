#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadListChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("ヘッド一覧の並び順とプレビュー", 0f) == true) yield break;
            CheckOrder();
            onJudgmentLine?.Invoke("PASS 241c 装備中・所持・未所持の順と各グループ内のカタログ順");
            CheckColours();
            onJudgmentLine?.Invoke("PASS 241c 全白・全黒の円内色と円外の背景色、不正な入力長");

            var heads = WaxHeadCatalog.Original;
            Require(heads.Count == 193, "241c ヘッドの総数が193件ではありません。");
            for (int i = 0; i < heads.Count; i++)
            {
                var head = heads[i];
                if (reportProgress?.Invoke(head.DisplayName, (float)i / heads.Count) == true) yield break;
                var preview = WaxHeadPreviewCache.BuildPreview(head);
                Require(preview != null && preview.Length == PreviewLength,
                    $"241c プレビューのサイズが不一致です。{head.HeadId}");
                var swatch = WaxHeadPreviewData.BuildSwatch(head.DiameterMm);
                Require(preview.SequenceEqual(swatch) == string.IsNullOrEmpty(head.PatternResource),
                    $"241c 柄またはスウォッチが不一致です。{head.HeadId}");
                yield return null;
            }
            onJudgmentLine?.Invoke("PASS 241c 全193件のプレビューデータ生成");
        }

        private const int Size = WaxHeadPreviewData.PreviewSize;
        private const int PreviewLength = Size * Size * 3;

        private static void CheckOrder()
        {
            var heads = WaxHeadCatalog.All;
            var state = new WaxProductState { EquippedHeadId = heads[5].HeadId };
            state.OwnedHeadIds.Add(heads[5].HeadId);
            state.OwnedHeadIds.Add(heads[3].HeadId);
            state.OwnedHeadIds.Add(heads[1].HeadId);
            var expected = new[] { heads[5], heads[0], heads[1], heads[3] }
                .Concat(heads.Where((head, index) => index == 2 || index == 4 || index > 5));
            Require(WaxHeadListOrder.Sort(heads, state).SequenceEqual(expected),
                "241c ヘッドの並び順が不一致です。");
        }

        private static void CheckColours()
        {
            const int pixels = WaxHeadPatternData.BakeSize * WaxHeadPatternData.BakeSize;
            Require(WaxHeadPreviewData.BuildColours(null) == null &&
                WaxHeadPreviewData.BuildColours(new byte[pixels - 1]) == null &&
                WaxHeadPreviewData.BuildColours(new byte[pixels + 1]) == null,
                "241c 不正な入力長で null が返りません。");

            var white = WaxHeadPreviewData.BuildColours(Enumerable.Repeat((byte)255, pixels).ToArray());
            var black = WaxHeadPreviewData.BuildColours(new byte[pixels]);
            Require(white.Length == PreviewLength && black.Length == PreviewLength,
                "241c RGBの出力サイズが不一致です。");
            for (int y = 0; y < Size; y++)
            {
                for (int x = 0; x < Size; x++)
                {
                    int offset = (y * Size + x) * 3;
                    float dx = x + 0.5f - Size / 2f;
                    float dy = y + 0.5f - Size / 2f;
                    if (dx * dx + dy * dy <= Size * Size / 4f)
                    {
                        Require(white[offset] == 158 && white[offset + 1] == 26 && white[offset + 2] == 31 &&
                            black[offset] < white[offset] && black[offset + 1] < white[offset + 1] &&
                            black[offset + 2] < white[offset + 2], "241c 円内の色が不一致です。");
                    }
                    else
                    {
                        Require(white[offset] == 224 && white[offset + 1] == 224 && white[offset + 2] == 224 &&
                            black[offset] == 224 && black[offset + 1] == 224 && black[offset + 2] == 224,
                            "241c 円外の背景色が不一致です。");
                    }
                }
            }
        }
    }
}
#endif
