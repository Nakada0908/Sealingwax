#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxInventoryQueryChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("在庫ロットの並べ替えと色検索", 0f) == true) yield break;

            var state = new WaxProductState();
            WaxLot Stock(Color colour, int beads)
            {
                var totals = WaxColorTotals.FromUnits(WaxParticleColor.ToUnits(colour),
                    beads * WaxBeadMelting.ParticlesPerBead);
                var lot = new WaxLot(state.NextLotId++, "octagon", beads * WaxBeadMelting.GramsPerBead,
                    totals, WaxKind.Runny, WaxGlitterKind.None, 0, false);
                state.Lots.Add(lot);
                return lot;
            }

            var white = Stock(Color.white, 1);
            var blue = Stock(Color.blue, 2);
            var green = Stock(Color.green, 3);
            var black = Stock(Color.black, 1);
            var gold = Stock(WaxParticleColor.Gold, 3);
            var grey = Stock(Color.gray, 1);
            var red = Stock(Color.red, 2);
            state.Lots.Reverse();
            Require(WaxInventoryQuery.Sort(state.Lots, WaxInventorySort.Hue)
                .SequenceEqual(new[] { red, gold, green, blue, white, black, grey }) &&
                WaxInventoryQuery.HueOf(Color.gray) == -1f, "243 色相順または無彩色の位置が不一致です。");
            Require(WaxInventoryQuery.Sort(state.Lots, WaxInventorySort.Amount)
                .SequenceEqual(new[] { green, gold, blue, red, white, black, grey }),
                "243 量の降順または同量のロットID順が不一致です。");
            onJudgmentLine?.Invoke("PASS 243 色相順、無彩色の後置、量の降順と同順位のロットID順");

            Require(WaxInventoryQuery.TryParseHex("#FF1000", out var target) &&
                target.Equals(new Color(1f, 16f / 255f, 0f)) &&
                WaxInventoryQuery.TryParseHex("ff1000", out var plain) && plain.Equals(target),
                "243 色コードの解析結果が不一致です。");
            foreach (string invalid in new[] { "", "#12345", "1234567", "GG0000", "#12 456", "12345\0" })
                Require(!WaxInventoryQuery.TryParseHex(invalid, out _), "243 不正な色コードを受理しました。");
            Require(WaxInventoryQuery.NearestByColour(state.Lots, target, 4)
                .SequenceEqual(new[] { red, gold, grey, black }) &&
                WaxInventoryQuery.NearestByColour(state.Lots, target, 0).Count == 0,
                "243 RGB距離順または検索件数の上限が不一致です。");
            onJudgmentLine?.Invoke("PASS 243 色コードの解析、RGB距離順と検索件数の上限");

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, WaxProductSave.FileName);
                var save = new WaxProductSave(path);
                var transactions = new WaxProductTransactions(state, save);
                var inputs = new[]
                {
                    new WaxBlendInput { LotId = blue.LotId, Grams = 0.3m },
                    new WaxBlendInput { LotId = red.LotId, Grams = 0.3m }
                };
                Require(WaxBlending.TryBlend(state, transactions, 1, inputs, "octagon", out var mixedId) &&
                    state.LotUseCounter == 2 && blue.LastUsedSeq == 1 && red.LastUsedSeq == 2 &&
                    WaxInventoryQuery.Sort(state.Lots, WaxInventorySort.Recent).Select(lot => lot.LotId)
                        .SequenceEqual(new[] { red.LotId, blue.LotId, white.LotId, green.LotId,
                            black.LotId, gold.LotId, grey.LotId, mixedId }),
                    "243 混合後の使用順または未使用ロットのID順が不一致です。");
                Require(!WaxBlending.TryBlend(state, transactions, 1, inputs, "octagon", out _) &&
                    state.LotUseCounter == 2, "243 混合の再送で使用順が変わりました。");
                Require(WaxWorkshopAdapter.TryReserve(state, transactions, 2, green.LotId, 0.3m) &&
                    state.LotUseCounter == 3 && green.LastUsedSeq == 3 &&
                    WaxProductSave.Snapshot(save.Load()) == WaxProductSave.Snapshot(state),
                    "243 工房予約の使用記録または保存結果が不一致です。");
                onJudgmentLine?.Invoke("PASS 243 混合と工房予約の使用順、未使用ロットの後置と保存");

                var legacy = JObject.Parse(File.ReadAllText(path));
                var savedState = (JObject)legacy["State"];
                savedState.Remove("LotUseCounter");
                foreach (JObject lot in savedState["Lots"]) lot.Remove("LastUsedSeq");
                ((JObject)savedState["WorkshopBatch"]).Remove("LastUsedSeq");
                File.WriteAllText(path, legacy.ToString());
                var loaded = save.Load();
                Require(loaded.Lots.Count == state.Lots.Count && loaded.LotUseCounter == 0 &&
                    loaded.Lots.All(lot => lot.LastUsedSeq == 0) && loaded.WorkshopBatch?.LastUsedSeq == 0,
                    "243 旧セーブの使用記録を初期値0で復元できませんでした。");
                onJudgmentLine?.Invoke("PASS 243 使用記録のない旧セーブの読み込み");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield return null;
        }
    }
}
#endif
