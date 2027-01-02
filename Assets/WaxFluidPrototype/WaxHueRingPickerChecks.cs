#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHueRingPickerChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("色相環ピッカー（HSV⇔RGB往復・調合目標色・在庫ロット色検索）", 0f) == true)
                yield break;

            CheckHsvRoundTrip(onJudgmentLine);
            CheckPickerAndBlendingGuideWiring(onJudgmentLine);
            CheckInventoryLotSearchWiring(onJudgmentLine);
            CheckSvSquareGeometryStateAndBlendingTarget(onJudgmentLine);
            yield return null;
        }

        private static void CheckHsvRoundTrip(Action<string> onJudgmentLine)
        {
            var representative = new[]
            {
                Color.red,
                new Color(1f, 1f, 0f, 1f),
                Color.green,
                new Color(0f, 1f, 1f, 1f),
                Color.blue,
                new Color(1f, 0f, 1f, 1f),
                Color.black,
                Color.white,
                Color.gray,
            };

            for (int i = 0; i < representative.Length; i++)
                RequireRgbRoundTrip(representative[i], $"代表色[{i}]");

            for (int i = 0; i < WaxParticleColor.PaletteCount; i++)
                RequireRgbRoundTrip(WaxParticleColor.PaletteColor(i), $"パレット[{i}:{WaxParticleColor.PaletteName(i)}]");

            var rng = new System.Random(306);
            for (int i = 0; i < 200; i++)
            {
                var sample = new Color(
                    (float)rng.NextDouble(),
                    (float)rng.NextDouble(),
                    (float)rng.NextDouble(),
                    1f);
                RequireRgbRoundTrip(sample, $"ランダムRGB[{i}]");
            }

            for (int i = 0; i < 200; i++)
            {
                float h = (float)rng.NextDouble();
                float s = 0.05f + 0.95f * (float)rng.NextDouble();
                float v = 0.05f + 0.95f * (float)rng.NextDouble();
                Color rgb = WaxColorHsv.HsvToRgb(h, s, v);
                WaxColorHsv.RgbToHsv(rgb, out float h2, out float s2, out float v2);
                Require(HueDistance(h, h2) <= 1e-4f
                    && Mathf.Abs(s - s2) <= 1e-4f
                    && Mathf.Abs(v - v2) <= 1e-4f,
                    $"306 ランダムHSV[{i}]往復不一致: ({h:F5},{s:F5},{v:F5}) → ({h2:F5},{s2:F5},{v2:F5})");
            }

            // 色相の負値・1超折返しと無彩色の HueOf 整合
            Require(ColorNear(WaxColorHsv.HsvToRgb(-0.25f, 0.8f, 0.9f), WaxColorHsv.HsvToRgb(0.75f, 0.8f, 0.9f), 1e-5f)
                && ColorNear(WaxColorHsv.HsvToRgb(1.25f, 0.8f, 0.9f), WaxColorHsv.HsvToRgb(0.25f, 0.8f, 0.9f), 1e-5f)
                && WaxColorHsv.NormalizeHue(1f) == 0f
                && WaxColorHsv.NormalizeHue(float.NaN) == 0f
                && WaxColorHsv.NormalizeHue(float.PositiveInfinity) == 0f,
                "306 色相の正規化または折返し一致に失敗しました。");

            Require(WaxInventoryQuery.HueOf(Color.gray) == -1f
                && WaxInventoryQuery.HueOf(Color.black) == -1f
                && WaxInventoryQuery.HueOf(Color.white) == -1f
                && Mathf.Abs(WaxInventoryQuery.HueOf(Color.red) - 0f) <= 1e-5f
                && Mathf.Abs(WaxInventoryQuery.HueOf(Color.green) - (1f / 3f)) <= 1e-5f
                && Mathf.Abs(WaxInventoryQuery.HueOf(Color.blue) - (2f / 3f)) <= 1e-5f,
                "306 WaxInventoryQuery.HueOf と WaxColorHsv の整合に失敗しました。");

            onJudgmentLine?.Invoke($"PASS 306 HSV⇔RGB 往復一致（代表色・パレット{WaxParticleColor.PaletteCount}色・ランダム各200件・色相折返し）");
        }

        private static void CheckPickerAndBlendingGuideWiring(Action<string> onJudgmentLine)
        {
            var ringRect = new Rect(10f, 20f, 100f, 100f);
            Vector2 center = new(60f, 70f);
            float midR = 50f * WaxHueRingPickerState.RingMidRadiusFraction;

            // リング内外判定
            Require(!WaxHueRingPickerState.TryHueAtPoint(ringRect, center, requireOnRing: true, out _),
                "306 色相環の中心点がリング上として受理されました。");
            Require(!WaxHueRingPickerState.TryHueAtPoint(ringRect, new Vector2(center.x + 60f, center.y), requireOnRing: true, out _),
                "306 色相環の外側がリング上として受理されました。");

            var cardinalPoints = new[]
            {
                (point: new Vector2(center.x + midR, center.y), expectedHue: 0f),
                (point: new Vector2(center.x, center.y - midR), expectedHue: 0.25f),
                (point: new Vector2(center.x - midR, center.y), expectedHue: 0.50f),
                (point: new Vector2(center.x, center.y + midR), expectedHue: 0.75f),
            };
            for (int i = 0; i < cardinalPoints.Length; i++)
            {
                var (point, expectedHue) = cardinalPoints[i];
                Require(WaxHueRingPickerState.TryHueAtPoint(ringRect, point, requireOnRing: true, out float hue)
                    && HueDistance(hue, expectedHue) <= 1e-4f,
                    $"306 色相環4方位[{i}]の色相角が不一致です: expected={expectedHue}, actual={hue}");
                Vector2 knob = WaxHueRingPickerState.IndicatorCenter(ringRect, expectedHue);
                Require(Vector2.Distance(knob, point) <= 0.01f,
                    $"306 色相環4方位[{i}]のインジケータ座標が不一致です: expected={point}, actual={knob}");
            }

            // ドラッグ追跡・S/V変更・無彩色往復での色相保持
            var picker = new WaxHueRingPickerState(WaxParticleColor.Red);
            Require(picker.BeginRingDrag(ringRect, cardinalPoints[1].point, out bool startedChanged)
                && picker.IsDraggingRing && startedChanged
                && HueDistance(picker.Hue, 0.25f) <= 1e-4f,
                "306 リングドラッグ開始で色相が更新されませんでした。");
            Require(picker.UpdateRingDrag(ringRect, new Vector2(center.x - 80f, center.y))
                && HueDistance(picker.Hue, 0.50f) <= 1e-4f,
                "306 リング外へのドラッグ追跡が失敗しました。");
            picker.EndRingDrag();
            Require(!picker.IsDraggingRing, "306 ドラッグ終了後も IsDraggingRing が true のままです。");

            float savedHue = picker.Hue;
            Require(picker.SetSaturation(0f) && ColorNear(picker.CurrentColor, new Color(picker.Value, picker.Value, picker.Value, 1f), 1e-5f),
                "306 彩度0で無彩色になりませんでした。");
            picker.SyncFromRgb(new Color(picker.Value, picker.Value, picker.Value, 1f));
            Require(HueDistance(picker.Hue, savedHue) <= 1e-4f,
                "306 無彩色同期時に直前の色相が保持されませんでした。");

            // 調合画面の目標色 → ガイド計算への伝達
            var state = new WaxProductState
            {
                MoneyYen = 2000,
                UnlockedColourIds = { "red", "gold", "blue" },
                Lots =
                {
                    new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead * 5),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    new WaxLot(2, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead * 5),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                },
                NextLotId = 3,
                NextTransactionId = 1,
            };

            var session = new WaxBlendingSession();
            session.SetGuidePieces(2);

            // ピッカー経由で赤＋金の等量色を設定 → 在庫のみで調合可能
            Color stockTarget = (WaxParticleColor.Red + WaxParticleColor.Gold) * 0.5f;
            picker.SyncFromRgb(stockTarget);
            Require(session.TrySetTargetColor(picker.CurrentColor)
                && ColorNear(session.TargetColor, stockTarget, 1e-5f)
                && session.TryRefreshGuide(state)
                && session.LastGuide != null
                && session.LastGuide.Class == WaxGuideClass.MakeableWithStock
                && session.LastGuide.Steps.Count == 2
                && session.LastGuide.Steps.Any(step => step.LotId == 1 && step.Pieces == 1)
                && session.LastGuide.Steps.Any(step => step.LotId == 2 && step.Pieces == 1),
                "306 ピッカー経由の目標色が調合ガイド（在庫のみ）へ渡りませんでした。");

            // TrySetTargetColorFromHsv 経由で青を設定 → 購入が必要
            WaxColorHsv.RgbToHsv(WaxParticleColor.Blue, out float blueH, out float blueS, out float blueV);
            session.SetGuidePieces(1);
            Require(!session.TrySetTargetColorFromHsv(float.NaN, 1f, 1f)
                && session.TrySetTargetColorFromHsv(blueH, blueS, blueV)
                && ColorNear(session.TargetColor, WaxParticleColor.Blue, 1e-4f)
                && session.TryRefreshGuide(state)
                && session.LastGuide != null
                && session.LastGuide.Class == WaxGuideClass.NeedsPurchase
                && session.LastGuide.Steps.Count == 1
                && session.LastGuide.Steps[0].LotId == 0
                && session.LastGuide.Steps[0].ColourId == "blue"
                && session.LastGuide.Steps[0].Pieces == 1,
                "306 HSV経由の目標色が調合ガイド（要購入）へ渡りませんでした。");

            // 既存の Hex 入力による目標色設定も併存していること
            string redHex = WaxColorHsv.FormatHex(WaxParticleColor.Red);
            Require(session.TrySetTargetColorFromHex(redHex)
                && session.LastGuide == null
                && ColorNear(session.TargetColor, WaxParticleColor.Red, 0.01f),
                "306 既存の Hex 入力による目標色設定が維持されていません。");

            onJudgmentLine?.Invoke("PASS 306 色相環ピッカー操作と調合目標色→ガイド計算への伝達（Hex併存含む）");
        }

        private static void CheckInventoryLotSearchWiring(Action<string> onJudgmentLine)
        {
            var state = new WaxProductState();
            WaxLot Stock(Color colour)
            {
                var totals = WaxColorTotals.FromUnits(WaxParticleColor.ToUnits(colour), WaxBeadMelting.ParticlesPerBead);
                var lot = new WaxLot(state.NextLotId++, WaxShopCatalog.ShapeId, WaxBeadMelting.GramsPerBead,
                    totals, WaxKind.Runny, WaxGlitterKind.None, 0, false);
                state.Lots.Add(lot);
                return lot;
            }

            WaxLot red = Stock(Color.red);
            WaxLot green = Stock(Color.green);
            WaxLot blue = Stock(Color.blue);
            WaxLot gold = Stock(WaxParticleColor.Gold);

            var search = new WaxLotColourSearchState();
            var result = new List<WaxLot>();

            // ピッカーを開いて青を選び、キャンセル時は検索条件が変わらないこと
            search.OpenPicker();
            Require(search.PickerOpen, "306 在庫ロット色検索のピッカーが開きませんでした。");
            search.PickerState.SetHsv(2f / 3f, 1f, 1f);
            search.CancelPicker();
            Require(!search.PickerOpen && !search.SearchColour.HasValue,
                "306 キャンセル時に色相環ピッカーの色が検索条件へ反映されました。");

            // 再度開いて青を確定 → 検索条件・HexInput・NearestByColour結果へ反映されること
            search.OpenPicker();
            search.PickerState.SetHsv(2f / 3f, 1f, 1f);
            search.ApplyPickerColour();
            search.QueryInto(state.Lots, result);
            var expectedBlue = WaxInventoryQuery.NearestByColour(state.Lots, Color.blue, state.Lots.Count);
            Require(!search.PickerOpen
                && search.SearchColour.HasValue
                && ColorNear(search.SearchColour.Value, Color.blue, 1e-4f)
                && search.HexInput == WaxColorHsv.FormatHex(Color.blue)
                && !search.HexInvalid
                && result.Count == expectedBlue.Count
                && result[0].LotId == blue.LotId
                && result.Select(lot => lot.LotId).SequenceEqual(expectedBlue.Select(lot => lot.LotId)),
                "306 ピッカーで確定した青が在庫ロット色検索へ反映されませんでした。");

            // 緑へ変更すると先頭ロットが緑へ切り替わること
            search.OpenPicker();
            search.PickerState.SetHsv(1f / 3f, 1f, 1f);
            search.ApplyPickerColour();
            search.QueryInto(state.Lots, result);
            Require(result.Count > 0 && result[0].LotId == green.LotId,
                "306 ピッカーで確定した緑が在庫ロット色検索の先頭に反映されませんでした。");

            // 既存の Hex 検索・無効 Hex・解除・並び替えが併存すること
            Require(search.TryApplyHex(WaxColorHsv.FormatHex(Color.red))
                && !search.HexInvalid
                && search.SearchColour.HasValue,
                "306 既存の Hex 色検索が動作しませんでした。");
            search.QueryInto(state.Lots, result);
            Require(result.Count > 0 && result[0].LotId == red.LotId,
                "306 Hex 色検索の結果が不一致です。");

            Require(!search.TryApplyHex("INVALID") && search.HexInvalid,
                "306 無効な Hex 文字列が拒否されませんでした。");

            search.ClearSearch();
            Require(!search.SearchColour.HasValue && !search.HexInvalid && !search.PickerOpen,
                "306 検索解除で状態がクリアされませんでした。");

            search.SetSort(WaxInventorySort.Hue);
            search.QueryInto(state.Lots, result);
            Require(result.Count == 4 && result[0].LotId == red.LotId && result[1].LotId == gold.LotId,
                "306 検索解除後の色相順ソートが不一致です。");

            onJudgmentLine?.Invoke("PASS 306 在庫ロット色検索へのピッカー結線（確定・キャンセル・Hex併存・解除）");
        }

        private static void CheckSvSquareGeometryStateAndBlendingTarget(Action<string> onJudgmentLine)
        {
            var pickerRect = new Rect(10f, 20f, 100f, 100f);
            Vector2 center = new(60f, 70f);
            float midR = 50f * WaxHueRingPickerState.RingMidRadiusFraction;
            Rect sq = WaxHueRingPickerState.SvSquareRect(pickerRect);

            Require(sq.width > 0f && sq.height > 0f && Mathf.Abs(sq.width - sq.height) <= 1e-4f,
                $"306 SV四角の矩形が正の正方形ではありません: {sq}");

            // 四角とリングのヒット領域が重ならないこと
            var corners = new[]
            {
                (point: new Vector2(sq.xMin, sq.yMin), expectedS: 0f, expectedV: 1f),
                (point: new Vector2(sq.xMax, sq.yMin), expectedS: 1f, expectedV: 1f),
                (point: new Vector2(sq.xMin, sq.yMax), expectedS: 0f, expectedV: 0f),
                (point: new Vector2(sq.xMax, sq.yMax), expectedS: 1f, expectedV: 0f),
            };
            for (int i = 0; i < corners.Length; i++)
            {
                var (point, expectedS, expectedV) = corners[i];
                Require(!WaxHueRingPickerState.TryHueAtPoint(pickerRect, point, requireOnRing: true, out _),
                    $"306 SV四角の頂点[{i}]がリングのヒット領域と重複しています: {point}");
                Require(WaxHueRingPickerState.TrySvAtPoint(pickerRect, point, requireInsideSquare: true, out float s, out float v)
                    && Mathf.Abs(s - expectedS) <= 1e-4f
                    && Mathf.Abs(v - expectedV) <= 1e-4f,
                    $"306 SV四角の頂点[{i}]のSV変換が不一致です: expected=({expectedS},{expectedV}), actual=({s},{v})");
                Vector2 indicator = WaxHueRingPickerState.SvIndicatorCenter(pickerRect, expectedS, expectedV);
                Require(Vector2.Distance(indicator, point) <= 0.01f,
                    $"306 SV四角の頂点[{i}]のインジケータ座標が不一致です: expected={point}, actual={indicator}");
            }

            // リング上4方位・矩形外がSV四角内として受理されないこと
            var outsidePoints = new[]
            {
                new Vector2(center.x + midR, center.y),
                new Vector2(center.x, center.y - midR),
                new Vector2(center.x - midR, center.y),
                new Vector2(center.x, center.y + midR),
                new Vector2(pickerRect.xMin - 10f, center.y),
            };
            for (int i = 0; i < outsidePoints.Length; i++)
            {
                Require(!WaxHueRingPickerState.TrySvAtPoint(pickerRect, outsidePoints[i], requireInsideSquare: true, out _, out _),
                    $"306 SV四角外の座標[{i}]が四角内として受理されました: {outsidePoints[i]}");
            }

            // 中央 (0.5, 0.5)
            Require(WaxHueRingPickerState.TrySvAtPoint(pickerRect, center, requireInsideSquare: true, out float cs, out float cv)
                && Mathf.Abs(cs - 0.5f) <= 1e-4f
                && Mathf.Abs(cv - 0.5f) <= 1e-4f
                && Vector2.Distance(WaxHueRingPickerState.SvIndicatorCenter(pickerRect, 0.5f, 0.5f), center) <= 0.01f,
                "306 SV四角の中央座標⇔(0.5,0.5)往復が不一致です。");

            // 5×5 格子で SV → 座標 → SV → 座標 の往復検証
            for (int iy = 0; iy < 5; iy++)
            for (int ix = 0; ix < 5; ix++)
            {
                float s0 = ix / 4f;
                float v0 = iy / 4f;
                Vector2 p0 = WaxHueRingPickerState.SvIndicatorCenter(pickerRect, s0, v0);
                Require(WaxHueRingPickerState.TrySvAtPoint(pickerRect, p0, requireInsideSquare: true, out float s1, out float v1)
                    && Mathf.Abs(s1 - s0) <= 1e-4f
                    && Mathf.Abs(v1 - v0) <= 1e-4f,
                    $"306 SV格子({ix},{iy})の座標→SV往復が不一致です: ({s0},{v0}) → ({s1},{v1})");
                Vector2 p1 = WaxHueRingPickerState.SvIndicatorCenter(pickerRect, s1, v1);
                Require(Vector2.Distance(p0, p1) <= 0.01f,
                    $"306 SV格子({ix},{iy})のSV→座標往復が不一致です: {p0} → {p1}");
            }

            // 四角内の任意座標で 座標 → SV → 座標 の往復検証
            var arbitraryPoints = new[]
            {
                new Vector2(sq.xMin + sq.width * 0.13f, sq.yMin + sq.height * 0.27f),
                new Vector2(sq.xMin + sq.width * 0.71f, sq.yMin + sq.height * 0.44f),
                new Vector2(sq.xMin + sq.width * 0.89f, sq.yMin + sq.height * 0.91f),
            };
            for (int i = 0; i < arbitraryPoints.Length; i++)
            {
                Vector2 p0 = arbitraryPoints[i];
                Require(WaxHueRingPickerState.TrySvAtPoint(pickerRect, p0, requireInsideSquare: true, out float s, out float v),
                    $"306 SV四角内の任意座標[{i}]が受理されませんでした: {p0}");
                Vector2 p1 = WaxHueRingPickerState.SvIndicatorCenter(pickerRect, s, v);
                Require(Vector2.Distance(p0, p1) <= 0.01f,
                    $"306 SV四角内の任意座標[{i}]の往復が不一致です: {p0} → {p1}");
            }

            // requireInsideSquare: false で四角外が [0,1] にクランプされること
            Require(WaxHueRingPickerState.TrySvAtPoint(pickerRect, new Vector2(sq.xMin - 40f, sq.yMin - 30f),
                requireInsideSquare: false, out float clampS0, out float clampV1)
                && Mathf.Approximately(clampS0, 0f) && Mathf.Approximately(clampV1, 1f)
                && WaxHueRingPickerState.TrySvAtPoint(pickerRect, new Vector2(sq.xMax + 40f, sq.yMax + 30f),
                requireInsideSquare: false, out float clampS1, out float clampV0)
                && Mathf.Approximately(clampS1, 1f) && Mathf.Approximately(clampV0, 0f),
                "306 SV四角外ドラッグ時のクランプが不一致です。");

            // 初期色からの S/V 保持
            Color initial = WaxColorHsv.HsvToRgb(0.35f, 0.42f, 0.68f);
            var picker = new WaxHueRingPickerState(initial);
            Require(HueDistance(picker.Hue, 0.35f) <= 1e-4f
                && Mathf.Abs(picker.Saturation - 0.42f) <= 1e-4f
                && Mathf.Abs(picker.Value - 0.68f) <= 1e-4f,
                $"306 初期色からのHSV初期化が不一致です: ({picker.Hue},{picker.Saturation},{picker.Value})");

            // 四角ドラッグで S/V 更新（Hue 不変）＋四角外追従クランプ＋終了フラグ
            Vector2 svPoint1 = WaxHueRingPickerState.SvIndicatorCenter(pickerRect, 0.35f, 0.60f);
            Require(picker.BeginSquareDrag(pickerRect, svPoint1, out bool sqChanged)
                && sqChanged
                && picker.IsDraggingSquare
                && !picker.IsDraggingRing
                && picker.IsDragging
                && HueDistance(picker.Hue, 0.35f) <= 1e-4f
                && Mathf.Abs(picker.Saturation - 0.35f) <= 1e-4f
                && Mathf.Abs(picker.Value - 0.60f) <= 1e-4f
                && ColorNear(picker.CurrentColor, WaxColorHsv.HsvToRgb(0.35f, 0.35f, 0.60f), 1e-5f),
                "306 四角ドラッグ開始でS/Vが更新されませんでした。");

            Require(picker.UpdateSquareDrag(pickerRect, new Vector2(sq.xMax + 30f, sq.yMin - 30f))
                && HueDistance(picker.Hue, 0.35f) <= 1e-4f
                && Mathf.Approximately(picker.Saturation, 1f)
                && Mathf.Approximately(picker.Value, 1f),
                "306 四角外へのドラッグ追従クランプが失敗しました。");

            picker.EndSquareDrag();
            Require(!picker.IsDraggingSquare && !picker.IsDragging,
                "306 EndSquareDrag 後も IsDraggingSquare が true のままです。");

            // リングドラッグで Hue を動かしても S/V が保持されること
            Require(picker.BeginSquareDrag(pickerRect, svPoint1, out _),
                "306 四角ドラッグの再開始に失敗しました。");
            picker.EndSquareDrag();
            Vector2 topRingPoint = new(center.x, center.y - midR);
            Require(picker.BeginRingDrag(pickerRect, topRingPoint, out bool ringChanged)
                && ringChanged
                && picker.IsDraggingRing
                && !picker.IsDraggingSquare
                && HueDistance(picker.Hue, 0.25f) <= 1e-4f
                && Mathf.Abs(picker.Saturation - 0.35f) <= 1e-4f
                && Mathf.Abs(picker.Value - 0.60f) <= 1e-4f,
                "306 リングドラッグ時にS/Vが保持されませんでした。");
            picker.EndDrag();
            Require(!picker.IsDragging, "306 EndDrag 後もドラッグ状態が残っています。");

            // 調合の目標色に SV が反映されること
            var productState = new WaxProductState
            {
                MoneyYen = 2000,
                UnlockedColourIds = { "red", "gold", "blue" },
                Lots =
                {
                    new WaxLot(1, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, WaxBeadMelting.ParticlesPerBead * 5),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                    new WaxLot(2, WaxShopCatalog.ShapeId, 1.5m,
                        WaxColorTotals.FromUnits(WaxParticleColor.GoldUnits, WaxBeadMelting.ParticlesPerBead * 5),
                        WaxKind.Tenacious, WaxGlitterKind.None, 0, false),
                },
                NextLotId = 3,
                NextTransactionId = 1,
            };
            var session = new WaxBlendingSession();
            session.SetGuidePieces(2);

            Color expectedTarget1 = WaxColorHsv.HsvToRgb(0.25f, 0.35f, 0.60f);
            Require(session.TrySetTargetColor(picker.CurrentColor)
                && ColorNear(session.TargetColor, expectedTarget1, 1e-5f),
                "306 ピッカーのH/S/Vが調合の目標色に反映されませんでした。");
            WaxColorHsv.RgbToHsv(session.TargetColor, out float th, out float ts, out float tv);
            Require(HueDistance(th, 0.25f) <= 1e-4f
                && Mathf.Abs(ts - 0.35f) <= 1e-4f
                && Mathf.Abs(tv - 0.60f) <= 1e-4f,
                $"306 調合目標色のHSV復元が不一致です: ({th},{ts},{tv})");

            // 四角ドラッグで別 SV へ動かして目標色変化とガイド計算成功を確認
            Vector2 svPoint2 = WaxHueRingPickerState.SvIndicatorCenter(pickerRect, 0.80f, 0.25f);
            Require(picker.BeginSquareDrag(pickerRect, svPoint2, out bool sqChanged2) && sqChanged2,
                "306 2回目の四角ドラッグで色が変化しませんでした。");
            picker.EndDrag();
            Color expectedTarget2 = WaxColorHsv.HsvToRgb(0.25f, 0.80f, 0.25f);
            Require(session.TrySetTargetColor(picker.CurrentColor)
                && ColorNear(session.TargetColor, expectedTarget2, 1e-5f)
                && !ColorNear(session.TargetColor, expectedTarget1, 0.05f)
                && session.TryRefreshGuide(productState)
                && session.LastGuide != null,
                "306 SV変更後の調合目標色反映またはガイド計算に失敗しました。");

            // V=0 の黒で SyncFromRgb しても Hue/Saturation が保持されること
            float keepHue = picker.Hue;
            float keepSat = picker.Saturation;
            Require(picker.SetValue(0f) && ColorNear(picker.CurrentColor, Color.black, 1e-5f),
                "306 明度0で黒になりませんでした。");
            picker.SyncFromRgb(picker.CurrentColor);
            Require(HueDistance(picker.Hue, keepHue) <= 1e-4f
                && Mathf.Abs(picker.Saturation - keepSat) <= 1e-4f
                && Mathf.Approximately(picker.Value, 0f),
                "306 明度0の同期時に直前の色相・彩度が保持されませんでした。");

            onJudgmentLine?.Invoke("PASS 306 SV四角の幾何往復・状態保持・調合目標色へのSV反映");
        }

        private static void RequireRgbRoundTrip(Color input, string label)
        {
            WaxColorHsv.RgbToHsv(input, out float h, out float s, out float v);
            Color rebuilt = WaxColorHsv.HsvToRgb(h, s, v);
            Require(ColorNear(input, rebuilt, 1e-5f),
                $"306 {label} の RGB→HSV→RGB 往復が不一致です: in={input}, out={rebuilt}, hsv=({h},{s},{v})");
        }

        private static bool ColorNear(Color a, Color b, float tolerance)
            => Mathf.Abs(a.r - b.r) <= tolerance
            && Mathf.Abs(a.g - b.g) <= tolerance
            && Mathf.Abs(a.b - b.b) <= tolerance;

        private static float HueDistance(float a, float b)
        {
            float d = Mathf.Abs(WaxColorHsv.NormalizeHue(a) - WaxColorHsv.NormalizeHue(b));
            return d > 0.5f ? 1f - d : d;
        }
    }
}
#endif
