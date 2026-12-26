#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPatternDataChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("柄データの変換とカタログ", 0f) == true) yield break;

            CheckAllWhiteAndAllBlack();
            onJudgmentLine?.Invoke("PASS 241a 全白は0・全黒は最大深さ相当（誤差1以内）");

            CheckLeftRightOrientation();
            onJudgmentLine?.Invoke("PASS 241a 左黒・右白で横方向が反転しない");

            CheckTopRowVerticalFlip();
            onJudgmentLine?.Invoke("PASS 241a 最上行だけ黒で z 最大行が深くなる（縦反転）");

            CheckInvalidLengths();
            onJudgmentLine?.Invoke("PASS 241a 不正な長さの入力で null");

            CheckCatalog();
            onJudgmentLine?.Invoke("PASS 241a 既存3定義と代表柄3点のカタログ定義");

            yield return null;
        }

        private static int ExpectedMaxUshort =>
            Mathf.RoundToInt(WaxHeadPatternData.PatternMaxDepthMm / WaxStampHeightfield.DepthUnit);

        private static void CheckAllWhiteAndAllBlack()
        {
            const int bakePixels = WaxHeadPatternData.BakeSize * WaxHeadPatternData.BakeSize;
            const int outSize = WaxStampHeightfield.Size;
            const int outPixels = outSize * outSize;

            var white = new byte[bakePixels];
            for (int i = 0; i < white.Length; i++) white[i] = 255;
            var whiteOut = WaxHeadPatternData.ConvertBakeLuminance(white);
            Require(whiteOut != null && whiteOut.Length == outPixels,
                "241a 全白入力の出力が null またはサイズ不一致です。");
            for (int i = 0; i < whiteOut.Length; i++)
                Require(whiteOut[i] == 0, $"241a 全白入力で非0の画素があります: index={i}, value={whiteOut[i]}");

            var black = new byte[bakePixels];
            var blackOut = WaxHeadPatternData.ConvertBakeLuminance(black);
            Require(blackOut != null && blackOut.Length == outPixels,
                "241a 全黒入力の出力が null またはサイズ不一致です。");
            int expected = ExpectedMaxUshort;
            for (int i = 0; i < blackOut.Length; i++)
                Require(Mathf.Abs(blackOut[i] - expected) <= 1,
                    $"241a 全黒入力の深さが想定外です: index={i}, value={blackOut[i]}, expected={expected}");
        }

        private static void CheckLeftRightOrientation()
        {
            const int bakeSize = WaxHeadPatternData.BakeSize;
            const int outSize = WaxStampHeightfield.Size;
            const int bakeHalf = bakeSize / 2;
            const int outHalf = outSize / 2;

            var input = new byte[bakeSize * bakeSize];
            for (int y = 0; y < bakeSize; y++)
            {
                int row = y * bakeSize;
                for (int x = bakeHalf; x < bakeSize; x++)
                    input[row + x] = 255;
            }

            var output = WaxHeadPatternData.ConvertBakeLuminance(input);
            Require(output != null && output.Length == outSize * outSize,
                "241a 左右分割入力の出力が null またはサイズ不一致です。");
            int expected = ExpectedMaxUshort;
            for (int z = 0; z < outSize; z++)
            {
                int row = z * outSize;
                for (int x = 0; x < outHalf; x++)
                    Require(output[row + x] > 0 && Mathf.Abs(output[row + x] - expected) <= 1,
                        $"241a 左半分の深さが想定外です: x={x}, z={z}, value={output[row + x]}, expected={expected}");
                for (int x = outHalf; x < outSize; x++)
                    Require(output[row + x] == 0,
                        $"241a 右半分が0ではありません: x={x}, z={z}, value={output[row + x]}");
            }
        }

        private static void CheckTopRowVerticalFlip()
        {
            const int bakeSize = WaxHeadPatternData.BakeSize;
            const int outSize = WaxStampHeightfield.Size;

            var input = new byte[bakeSize * bakeSize];
            for (int i = 0; i < input.Length; i++) input[i] = 255;
            for (int x = 0; x < bakeSize; x++) input[x] = 0;

            var output = WaxHeadPatternData.ConvertBakeLuminance(input);
            Require(output != null && output.Length == outSize * outSize,
                "241a 最上行黒入力の出力が null またはサイズ不一致です。");
            int expectedHalf = Mathf.RoundToInt(WaxHeadPatternData.PatternMaxDepthMm * 0.5f / WaxStampHeightfield.DepthUnit);
            for (int z = 0; z < outSize - 1; z++)
            {
                int row = z * outSize;
                for (int x = 0; x < outSize; x++)
                    Require(output[row + x] == 0,
                        $"241a 最上行以外の行が0ではありません: x={x}, z={z}, value={output[row + x]}");
            }

            int topRow = (outSize - 1) * outSize;
            for (int x = 0; x < outSize; x++)
                Require(output[topRow + x] > 0 && Mathf.Abs(output[topRow + x] - expectedHalf) <= 1,
                    $"241a 出力最上行（z={outSize - 1}）の深さが想定外です: x={x}, value={output[topRow + x]}, expected={expectedHalf}");
        }

        private static void CheckInvalidLengths()
        {
            const int bakePixels = WaxHeadPatternData.BakeSize * WaxHeadPatternData.BakeSize;
            const int outPixels = WaxStampHeightfield.Size * WaxStampHeightfield.Size;

            Require(WaxHeadPatternData.ConvertBakeLuminance(null) == null,
                "241a null 入力で null が返りません。");
            Require(WaxHeadPatternData.ConvertBakeLuminance(Array.Empty<byte>()) == null,
                "241a 空配列入力で null が返りません。");
            Require(WaxHeadPatternData.ConvertBakeLuminance(new byte[bakePixels - 1]) == null,
                "241a 1バイト短い入力で null が返りません。");
            Require(WaxHeadPatternData.ConvertBakeLuminance(new byte[bakePixels + 1]) == null,
                "241a 1バイト長い入力で null が返りません。");
            Require(WaxHeadPatternData.ConvertBakeLuminance(new byte[outPixels]) == null,
                "241a 512x512 入力で null が返りません。");
        }

        private static void CheckCatalog()
        {
            var defaultHead = WaxHeadCatalog.Find("default");
            Require(defaultHead != null && defaultHead.DisplayName == "既定ヘッド" && defaultHead.PatternResource == null,
                "241a default の表示名または PatternResource が不一致です。");

            var small = WaxHeadCatalog.Find("small");
            Require(small != null && small.DisplayName == "小ヘッド" && small.PatternResource == null,
                "241a small の表示名または PatternResource が不一致です。");

            var large = WaxHeadCatalog.Find("large");
            Require(large != null && large.DisplayName == "大ヘッド" && large.PatternResource == null,
                "241a large の表示名または PatternResource が不一致です。");

            var patterns = new (string headId, string displayName, string resource)[]
            {
                ("pattern-hoshimachi-tsuki", "星待ち月", "hoshimachi-tsuki"),
                ("pattern-goben-no-ume", "五弁の梅", "goben-no-ume"),
                ("pattern-tabibito-no-rashinban", "旅人の羅針盤", "tabibito-no-rashinban"),
            };
            foreach (var p in patterns)
            {
                var head = WaxHeadCatalog.Find(p.headId);
                Require(head != null
                    && head.DisplayName == p.displayName
                    && head.PatternResource == p.resource
                    && head.RadiusMm == 12.5f
                    && head.PriceYen == 1500
                    && !head.IsDefaultOwned,
                    $"241a 代表柄 {p.headId} のカタログ定義が不一致です。");
            }
        }
    }
}
#endif
