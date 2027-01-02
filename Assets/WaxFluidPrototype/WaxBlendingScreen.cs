using System;
using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // 調合専用モードの判定・入退出（将来シーン分割する際もこの契約をそのまま移設できる）。
    internal static class WaxBlendingMode
    {
        internal static bool IsActive(WaxProductState state)
            => state != null && state.CurrentScreen == WaxScreenId.Blending;

        internal static bool ShowWorkshopPanels(WaxProductState state)
            => !IsActive(state);

        internal static bool AllowWorkshopInteraction(WaxProductState state)
            => state != null && state.CurrentScreen == WaxScreenId.Workshop;

        internal static bool AllowInventoryShortcut(WaxProductState state)
            => AllowWorkshopInteraction(state);

        internal static bool TryEnter(WaxProductState state)
            => state != null && WaxScreenFlow.TryGoTo(state, WaxScreenId.Blending);

        internal static bool TryExit(WaxProductState state)
            => state != null && state.CurrentScreen == WaxScreenId.Blending
                && WaxScreenFlow.TryGoTo(state, WaxScreenId.Workshop);
    }

    // 調合画面の表示補助（現在の状態一覧・結果予測・色名・色域外判定）。
    internal readonly struct WaxBlendingMaterialItem
    {
        internal readonly long LotId;
        internal readonly Color Color;
        internal readonly string ColorName;
        internal readonly string ShapeId;
        internal readonly string ShapeLabel;
        internal readonly string KindLabel;
        internal readonly decimal SelectedGrams;
        internal readonly decimal AvailableGrams;
        internal readonly WaxGlitterKind GlitterKind;
        internal readonly long GlitterUnits;
        internal readonly bool IsReuse;

        internal WaxBlendingMaterialItem(
            long lotId,
            Color color,
            string colorName,
            string shapeId,
            string shapeLabel,
            string kindLabel,
            decimal selectedGrams,
            decimal availableGrams,
            WaxGlitterKind glitterKind,
            long glitterUnits,
            bool isReuse)
        {
            LotId = lotId;
            Color = color;
            ColorName = colorName ?? string.Empty;
            ShapeId = shapeId ?? WaxShopCatalog.ShapeId;
            ShapeLabel = shapeLabel ?? string.Empty;
            KindLabel = kindLabel ?? string.Empty;
            SelectedGrams = selectedGrams;
            AvailableGrams = availableGrams;
            GlitterKind = glitterKind;
            GlitterUnits = glitterUnits;
            IsReuse = isReuse;
        }

        internal string FormatLine()
        {
            string tags = string.Empty;
            if (GlitterUnits > 0 && GlitterKind != WaxGlitterKind.None) tags += " ラメ";
            if (IsReuse) tags += " 再利用";
            return $"#{LotId} {ColorName} / {ShapeLabel} / {KindLabel} / {SelectedGrams:0.###}g{tags}";
        }
    }

    internal sealed class WaxBlendingResultPreview
    {
        internal WaxBlendPreview Blend;
        internal Color PredictedColor;
        internal decimal TotalGrams;
        internal string ColorName;
        internal string HexCode;
        internal string ShapeId;
        internal string ShapeLabel;
        internal string KindLabel;
        internal bool IsOutOfGamut;
        internal string GamutLabel;
        internal string ConfirmResultLine;
    }

    internal readonly struct WaxBlendingTargetColorStatus
    {
        internal readonly Color TargetColor;
        internal readonly string ColorName;
        internal readonly string HexCode;
        internal readonly bool IsOutOfGamut;
        internal readonly WaxGuideClass GuideClass;
        internal readonly string GamutLabel;

        internal WaxBlendingTargetColorStatus(
            Color targetColor,
            string colorName,
            string hexCode,
            bool isOutOfGamut,
            WaxGuideClass guideClass,
            string gamutLabel)
        {
            TargetColor = targetColor;
            ColorName = colorName ?? string.Empty;
            HexCode = hexCode ?? string.Empty;
            IsOutOfGamut = isOutOfGamut;
            GuideClass = guideClass;
            GamutLabel = gamutLabel ?? string.Empty;
        }
    }

    internal static class WaxBlendingPresentation
    {
        private const double ExactPaletteDistanceTolerance = 0.005;
        private const int GamutCheckPieces = 3;

        internal static string DescribeColorName(Color linearColor)
        {
            Vector3Int units = WaxParticleColor.ToUnits(linearColor);
            int paletteCount = WaxParticleColor.PaletteCount;
            int bestIndex = 0;
            double bestDistance = double.PositiveInfinity;
            for (int i = 0; i < paletteCount; i++)
            {
                WaxPaletteEntry entry = WaxParticleColor.Entry(i);
                if (entry.Units == units) return entry.Name;

                double dr = linearColor.r - entry.LinearRgb.r;
                double dg = linearColor.g - entry.LinearRgb.g;
                double db = linearColor.b - entry.LinearRgb.b;
                double distance = Math.Sqrt(dr * dr + dg * dg + db * db);
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestIndex = i;
                }
            }

            string nearestName = WaxParticleColor.PaletteName(bestIndex);
            return bestDistance <= ExactPaletteDistanceTolerance
                ? nearestName
                : $"{nearestName}系（混合色）";
        }

        internal static string FormatMouldName(string shapeId) => shapeId switch
        {
            null or "" or WaxShopCatalog.ShapeId => "八角形",
            "heart" => "ハート",
            "star" => "星",
            "sphere" => "球体",
            "sunflower" => "ひまわり",
            "duck" => "アヒル",
            "paw" => "肉球",
            _ => shapeId
        };

        internal static string FormatWaxKindName(WaxKind kind) => kind switch
        {
            WaxKind.Runny => "サラサラな蝋",
            WaxKind.Tenacious => "粘り強い蝋",
            WaxKind.GlitterTenacious => "ラメ入りの粘り強い蝋",
            WaxKind.Sunflower => "ヒマワリワックス",
            WaxKind.GlueGun => "透明グルースティック",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        internal static string FormatKindRatios(IReadOnlyDictionary<WaxKind, decimal> ratios)
        {
            if (ratios == null || ratios.Count == 0) return "—";
            int positiveCount = 0;
            WaxKind dominantKind = default;
            decimal dominantRatio = 0m;
            foreach (var pair in ratios)
            {
                if (pair.Value <= 0m) continue;
                positiveCount++;
                if (positiveCount == 1
                    || pair.Value > dominantRatio
                    || (pair.Value == dominantRatio && pair.Key < dominantKind))
                {
                    dominantKind = pair.Key;
                    dominantRatio = pair.Value;
                }
            }
            if (positiveCount == 0) return "—";
            string label = FormatWaxKindName(dominantKind);
            return positiveCount > 1 ? $"混合（{label}）" : label;
        }

        internal static bool IsOutsideUnlockedGamut(WaxProductState state, Color linearColor)
        {
            var gamutState = new WaxProductState();
            if (state != null)
            {
                foreach (string colourId in state.UnlockedColourIds)
                    gamutState.UnlockedColourIds.Add(colourId);
            }
            bool ok = WaxBlendGuide.FindGuide(gamutState, linearColor, GamutCheckPieces, out WaxBlendGuideResult guide);
            return !ok || guide.Class == WaxGuideClass.OutOfRange;
        }

        internal static string FormatSelectedStateHeader(int lotCount, decimal totalGrams)
            => lotCount > 0
                ? $"調合中の材料：{lotCount}件 / 合計 {totalGrams:0.###}g"
                : "調合中の材料：なし / 合計 0g";

        internal static string FormatEmptyResultLine()
            => "材料を選ぶと、作成されるロット（色・グラム・形）がここに表示されます。";

        internal static string FormatConfirmResultLine(
            decimal totalGrams,
            string colorName,
            string shapeLabel,
            WaxGlitterKind glitterKind,
            long glitterUnits,
            bool isReuse,
            bool isOutOfGamut)
        {
            string line = $"{totalGrams:0.###}g の {colorName}（{shapeLabel}）ロットを作成";
            if (glitterUnits > 0 && glitterKind != WaxGlitterKind.None) line += "・ラメあり";
            if (isReuse) line += "・再利用";
            if (isOutOfGamut) line += "【色域外・特注色扱い】";
            return line;
        }
    }

    // 調合専用画面の一時 UI 状態と既存ドメインへの結線。WaxProductState には一時状態を混ぜない。
    internal sealed class WaxBlendingSession
    {
        private readonly Dictionary<long, decimal> selectedGramsByLotId = new();
        private readonly List<long> selectionOrder = new();

        internal string SelectedShapeId { get; private set; } = WaxShopCatalog.ShapeId;
        internal Color TargetColor { get; private set; } = WaxParticleColor.Red;
        internal int GuidePieces { get; private set; } = WaxBeadMelting.BeadsPerBatch;
        internal int CustomColourPieces { get; private set; } = WaxBeadMelting.BeadsPerBatch;
        internal WaxBlendGuideResult LastGuide { get; private set; }
        internal string StatusMessage { get; set; } = "";

        internal int SelectedLotCount => selectedGramsByLotId.Count;
        internal bool CanUndoLastSelection => selectionOrder.Count > 0;

        internal decimal SelectedTotalGrams
        {
            get
            {
                decimal total = 0m;
                foreach (decimal grams in selectedGramsByLotId.Values)
                    total += grams;
                return total;
            }
        }

        internal bool TryEnter(WaxProductState state)
        {
            if (!WaxBlendingMode.TryEnter(state)) return false;
            PruneSelection(state);
            EnsureValidShape(state);
            StatusMessage = "";
            return true;
        }

        internal bool TryExit(WaxProductState state)
        {
            if (!WaxBlendingMode.TryExit(state)) return false;
            ClearSelection();
            LastGuide = null;
            StatusMessage = "";
            return true;
        }

        internal void ResetUiState()
        {
            ClearSelection();
            SelectedShapeId = WaxShopCatalog.ShapeId;
            LastGuide = null;
            StatusMessage = "";
        }

        internal bool IsLotSelected(long lotId) => selectedGramsByLotId.ContainsKey(lotId);

        internal bool TryGetSelectedGrams(long lotId, out decimal grams)
            => selectedGramsByLotId.TryGetValue(lotId, out grams);

        internal bool TrySelectLot(WaxProductState state, long lotId, decimal grams)
        {
            if (state == null) return false;
            WaxLot lot = state.FindLot(lotId);
            if (lot == null || lot.AmountGrams <= 0m)
            {
                selectedGramsByLotId.Remove(lotId);
                return false;
            }

            if (grams <= 0m)
            {
                RemoveSelectionKey(lotId);
                return true;
            }

            decimal clamped = grams > lot.AmountGrams ? lot.AmountGrams : grams;
            SetSelectionKey(lotId, clamped);
            return true;
        }

        internal bool ToggleLot(WaxProductState state, long lotId)
        {
            if (state == null) return false;
            if (RemoveSelectionKey(lotId)) return true;

            WaxLot lot = state.FindLot(lotId);
            if (lot == null || lot.AmountGrams <= 0m) return false;

            decimal defaultGrams = lot.AmountGrams < WaxBeadMelting.GramsPerBead
                ? lot.AmountGrams
                : WaxBeadMelting.GramsPerBead;
            SetSelectionKey(lotId, defaultGrams);
            return true;
        }

        internal bool TryAdjustLotGrams(WaxProductState state, long lotId, decimal deltaGrams)
        {
            if (state == null) return false;
            selectedGramsByLotId.TryGetValue(lotId, out decimal current);
            return TrySelectLot(state, lotId, current + deltaGrams);
        }

        internal bool TrySelectFullLot(WaxProductState state, long lotId)
        {
            if (state == null) return false;
            WaxLot lot = state.FindLot(lotId);
            if (lot == null || lot.AmountGrams <= 0m) return false;
            SetSelectionKey(lotId, lot.AmountGrams);
            return true;
        }

        internal bool TryUndoLastSelection() => TryUndoLastSelection(out _);

        internal bool TryUndoLastSelection(out long removedLotId)
        {
            removedLotId = 0;
            while (selectionOrder.Count > 0)
            {
                int lastIndex = selectionOrder.Count - 1;
                long candidate = selectionOrder[lastIndex];
                selectionOrder.RemoveAt(lastIndex);
                if (selectedGramsByLotId.Remove(candidate))
                {
                    removedLotId = candidate;
                    return true;
                }
            }
            return false;
        }

        internal void ClearSelection()
        {
            selectedGramsByLotId.Clear();
            selectionOrder.Clear();
        }

        internal void PruneSelection(WaxProductState state)
        {
            if (state == null)
            {
                ClearSelection();
                return;
            }
            if (selectedGramsByLotId.Count == 0)
            {
                selectionOrder.Clear();
                return;
            }

            var toRemove = new List<long>();
            var toClamp = new List<KeyValuePair<long, decimal>>();
            foreach (var pair in selectedGramsByLotId)
            {
                WaxLot lot = state.FindLot(pair.Key);
                if (lot == null || lot.AmountGrams <= 0m || pair.Value <= 0m)
                {
                    toRemove.Add(pair.Key);
                }
                else if (pair.Value > lot.AmountGrams)
                {
                    toClamp.Add(new KeyValuePair<long, decimal>(pair.Key, lot.AmountGrams));
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
                RemoveSelectionKey(toRemove[i]);
            for (int i = 0; i < toClamp.Count; i++)
                selectedGramsByLotId[toClamp[i].Key] = toClamp[i].Value;
        }

        private void SetSelectionKey(long lotId, decimal grams)
        {
            if (!selectedGramsByLotId.ContainsKey(lotId))
                selectionOrder.Add(lotId);
            selectedGramsByLotId[lotId] = grams;
        }

        private bool RemoveSelectionKey(long lotId)
        {
            bool removed = selectedGramsByLotId.Remove(lotId);
            if (removed) selectionOrder.Remove(lotId);
            return removed;
        }

        internal bool HasAvailableLots(WaxProductState state)
        {
            if (state == null) return false;
            for (int i = 0; i < state.Lots.Count; i++)
            {
                if (state.Lots[i] != null && state.Lots[i].AmountGrams > 0m) return true;
            }
            return false;
        }

        internal string FormatNextAction(WaxProductState state)
            => WaxOperationGuide.FormatBlendingNextAction(
                HasAvailableLots(state),
                SelectedLotCount,
                CanExecuteManualBlend(state));

        internal void CopySelectedMaterials(WaxProductState state, List<WaxBlendingMaterialItem> destination)
        {
            if (destination == null) return;
            destination.Clear();
            if (state == null || selectedGramsByLotId.Count == 0) return;

            for (int i = 0; i < selectionOrder.Count; i++)
            {
                long lotId = selectionOrder[i];
                if (!selectedGramsByLotId.TryGetValue(lotId, out decimal selectedGrams) || selectedGrams <= 0m)
                    continue;
                WaxLot lot = state.FindLot(lotId);
                if (lot == null || lot.AmountGrams <= 0m) continue;

                Color meanColor = lot.MeanColor;
                destination.Add(new WaxBlendingMaterialItem(
                    lot.LotId,
                    meanColor,
                    WaxBlendingPresentation.DescribeColorName(meanColor),
                    lot.ShapeId,
                    WaxBlendingPresentation.FormatMouldName(lot.ShapeId),
                    WaxBlendingPresentation.FormatKindRatios(lot.KindRatios),
                    selectedGrams,
                    lot.AmountGrams,
                    lot.GlitterKind,
                    lot.GlitterUnits,
                    lot.IsReuse));
            }
        }

        internal bool TryBuildManualBlendPreview(WaxProductState state, out WaxBlendingResultPreview preview)
        {
            preview = null;
            if (state == null || selectedGramsByLotId.Count == 0) return false;
            if (!IsShapeOwned(state, SelectedShapeId)) return false;

            var inputs = new List<WaxBlendInput>(selectedGramsByLotId.Count);
            for (int i = 0; i < state.Lots.Count; i++)
            {
                WaxLot lot = state.Lots[i];
                if (!selectedGramsByLotId.TryGetValue(lot.LotId, out decimal grams)) continue;
                inputs.Add(new WaxBlendInput { LotId = lot.LotId, Grams = grams });
            }
            if (inputs.Count == 0) return false;
            if (!WaxBlending.TryPreviewBlend(state, inputs, SelectedShapeId, out WaxBlendPreview blend))
                return false;

            string colorName = WaxBlendingPresentation.DescribeColorName(blend.PredictedColor);
            string shapeLabel = WaxBlendingPresentation.FormatMouldName(blend.ShapeId);
            bool isOutOfGamut = WaxBlendingPresentation.IsOutsideUnlockedGamut(state, blend.PredictedColor);
            string gamutLabel = isOutOfGamut
                ? "色域外（解放済みの基礎色のみでは再現不可・特注色扱い）"
                : "色域内（解放済みの基礎色の組み合わせ範囲内）";
            preview = new WaxBlendingResultPreview
            {
                Blend = blend,
                PredictedColor = blend.PredictedColor,
                TotalGrams = blend.TotalGrams,
                ColorName = colorName,
                HexCode = FormatHex(blend.PredictedColor),
                ShapeId = blend.ShapeId,
                ShapeLabel = shapeLabel,
                KindLabel = WaxBlendingPresentation.FormatKindRatios(blend.KindRatios),
                IsOutOfGamut = isOutOfGamut,
                GamutLabel = gamutLabel,
                ConfirmResultLine = WaxBlendingPresentation.FormatConfirmResultLine(
                    blend.TotalGrams,
                    colorName,
                    shapeLabel,
                    blend.GlitterKind,
                    blend.GlitterUnits,
                    blend.IsReuse,
                    isOutOfGamut),
            };
            return true;
        }

        internal bool TryEvaluateTargetColorStatus(WaxProductState state, out WaxBlendingTargetColorStatus status)
        {
            status = default;
            if (state == null) return false;
            if (!WaxBlendGuide.FindGuide(state, TargetColor, GuidePieces, out WaxBlendGuideResult guide))
                return false;

            bool isOutOfGamut = guide.Class == WaxGuideClass.OutOfRange;
            string gamutLabel = guide.Class switch
            {
                WaxGuideClass.OutOfRange => "色域外（特注色での購入が必要）",
                WaxGuideClass.MakeableWithStock => "色域内（在庫のみで作成可能）",
                WaxGuideClass.NeedsPurchase => "色域内（不足色の購入が必要）",
                WaxGuideClass.IntegerInexact => "色域内（粒数丸めで色差あり）",
                _ => string.Empty,
            };
            status = new WaxBlendingTargetColorStatus(
                TargetColor,
                WaxBlendingPresentation.DescribeColorName(TargetColor),
                FormatHex(TargetColor),
                isOutOfGamut,
                guide.Class,
                gamutLabel);
            return true;
        }

        internal bool TrySetShape(WaxProductState state, string shapeId)
        {
            if (!IsShapeOwned(state, shapeId)) return false;
            SelectedShapeId = shapeId;
            return true;
        }

        internal void EnsureValidShape(WaxProductState state)
        {
            if (!IsShapeOwned(state, SelectedShapeId))
                SelectedShapeId = WaxShopCatalog.ShapeId;
        }

        private static bool IsShapeOwned(WaxProductState state, string shapeId)
        {
            if (string.IsNullOrEmpty(shapeId)) return false;
            if (shapeId == WaxShopCatalog.ShapeId) return true;
            return state != null && state.OwnedMouldIds.Contains(shapeId);
        }

        internal bool CanExecuteManualBlend(WaxProductState state)
        {
            if (state == null || selectedGramsByLotId.Count == 0) return false;
            if (!IsShapeOwned(state, SelectedShapeId)) return false;
            foreach (var pair in selectedGramsByLotId)
            {
                WaxLot lot = state.FindLot(pair.Key);
                if (lot == null || pair.Value <= 0m || pair.Value > lot.AmountGrams) return false;
            }
            return true;
        }

        internal bool TryExecuteManualBlend(WaxProductState state, WaxProductTransactions transactions,
            out long resultLotId)
        {
            resultLotId = 0;
            if (state == null || transactions == null) return false;

            PruneSelection(state);
            EnsureValidShape(state);
            if (selectedGramsByLotId.Count == 0) return false;

            // state.Lots の順で入力リストを安定化する。
            var inputs = new List<WaxBlendInput>(selectedGramsByLotId.Count);
            for (int i = 0; i < state.Lots.Count; i++)
            {
                WaxLot lot = state.Lots[i];
                if (!selectedGramsByLotId.TryGetValue(lot.LotId, out decimal grams)) continue;
                inputs.Add(new WaxBlendInput { LotId = lot.LotId, Grams = grams });
            }
            if (inputs.Count == 0) return false;

            long txId = state.NextTransactionId++;
            bool committed = WaxBlending.TryBlend(state, transactions, txId, inputs, SelectedShapeId, out resultLotId);
            if (!committed)
            {
                if (!state.IsCommitted(txId)) state.NextTransactionId = txId;
                return false;
            }

            ClearSelection();
            if (LastGuide != null) TryRefreshGuide(state);
            return true;
        }

        internal bool TrySetTargetColor(Color linearColor)
        {
            if (!IsValidComponent(linearColor.r) || !IsValidComponent(linearColor.g)
                || !IsValidComponent(linearColor.b))
            {
                return false;
            }
            TargetColor = new Color(linearColor.r, linearColor.g, linearColor.b, 1f);
            LastGuide = null;
            return true;
        }

        internal bool TrySetTargetColorFromHex(string hex)
        {
            if (!WaxInventoryQuery.TryParseHex(hex, out Color parsed)) return false;
            return TrySetTargetColor(parsed);
        }

        internal bool TrySetTargetColorFromHsv(float hue, float saturation, float value)
        {
            if (float.IsNaN(hue) || float.IsInfinity(hue)
                || float.IsNaN(saturation) || float.IsInfinity(saturation)
                || float.IsNaN(value) || float.IsInfinity(value))
            {
                return false;
            }
            return TrySetTargetColor(WaxColorHsv.HsvToRgb(hue, saturation, value));
        }

        internal void SetGuidePieces(int pieces)
        {
            GuidePieces = Math.Max(1, pieces);
            LastGuide = null;
        }

        internal void SetCustomColourPieces(int pieces)
        {
            CustomColourPieces = Math.Max(1, pieces);
        }

        internal bool TryRefreshGuide(WaxProductState state)
        {
            if (state == null)
            {
                LastGuide = null;
                return false;
            }
            bool ok = WaxBlendGuide.FindGuide(state, TargetColor, GuidePieces, out WaxBlendGuideResult result);
            LastGuide = ok ? result : null;
            return ok;
        }

        internal bool TryApplyGuideStockToSelection(WaxProductState state)
        {
            if (state == null || LastGuide?.Steps == null || LastGuide.Steps.Count == 0) return false;

            var totals = new Dictionary<long, decimal>();
            for (int i = 0; i < LastGuide.Steps.Count; i++)
            {
                WaxGuideStep step = LastGuide.Steps[i];
                if (step == null || step.LotId <= 0 || step.Grams <= 0m) continue;
                totals.TryGetValue(step.LotId, out decimal current);
                totals[step.LotId] = current + step.Grams;
            }
            if (totals.Count == 0) return false;

            ClearSelection();
            bool anySelected = false;
            foreach (var pair in totals)
            {
                anySelected |= TrySelectLot(state, pair.Key, pair.Value);
            }
            return anySelected;
        }

        internal bool TryExecuteGuide(WaxProductState state, WaxProductTransactions transactions,
            out long resultLotId)
        {
            resultLotId = 0;
            if (state == null || transactions == null || LastGuide?.Steps == null || LastGuide.Steps.Count == 0)
                return false;

            EnsureValidShape(state);
            int purchaseCount = 0;
            for (int i = 0; i < LastGuide.Steps.Count; i++)
            {
                WaxGuideStep step = LastGuide.Steps[i];
                if (step != null && step.LotId == 0) purchaseCount++;
            }

            long purchaseBase = state.NextTransactionId;
            long blendId = purchaseBase + purchaseCount;
            state.NextTransactionId = blendId + 1;

            bool committed = WaxBlendExecution.TryExecuteGuide(
                state, transactions, purchaseBase, blendId, LastGuide.Steps, SelectedShapeId, out resultLotId);
            if (!committed)
            {
                // 途中まで確定済みの取引IDがある場合は巻き戻さない。
                bool anyCommitted = false;
                for (long id = purchaseBase; id <= blendId; id++)
                {
                    if (state.IsCommitted(id))
                    {
                        anyCommitted = true;
                        break;
                    }
                }
                if (!anyCommitted) state.NextTransactionId = purchaseBase;
                return false;
            }

            ClearSelection();
            TryRefreshGuide(state);
            return true;
        }

        internal bool CanBuyCustomColour(WaxProductState state)
        {
            if (state == null || CustomColourPieces < 1) return false;
            if (WaxParticleColor.ToUnits(TargetColor) == Vector3Int.zero) return false;
            return state.MoneyYen >= WaxCustomColourPurchase.PriceYenPerPiece * CustomColourPieces;
        }

        internal bool TryBuyCustomColour(WaxProductState state, WaxProductTransactions transactions)
        {
            if (state == null || transactions == null) return false;

            long txId = state.NextTransactionId++;
            bool committed = WaxCustomColourPurchase.TryBuyCustomColour(
                state, transactions, txId, TargetColor, CustomColourPieces);
            if (!committed)
            {
                if (!state.IsCommitted(txId)) state.NextTransactionId = txId;
                return false;
            }

            if (LastGuide != null) TryRefreshGuide(state);
            return true;
        }

        internal bool TrySaveRecipe(WaxProductState state, WaxProductTransactions transactions, string name)
        {
            if (state == null || transactions == null) return false;

            long txId = state.NextTransactionId++;
            bool committed = WaxRecipeBook.TrySaveColourRecipe(
                state, transactions, txId, name, TargetColor, GuidePieces);
            if (!committed && !state.IsCommitted(txId))
                state.NextTransactionId = txId;
            return committed;
        }

        internal bool TryApplyRecipe(WaxProductState state, int index)
        {
            if (state == null) return false;
            if (!WaxRecipeBook.TryApplyRecipe(state, index, GuidePieces, out WaxBlendGuideResult guide))
                return false;

            WaxRecipe recipe = state.Recipes[index];
            TargetColor = recipe.ColourTotals.MeanColor(recipe.ParticleCount);
            LastGuide = guide;
            return true;
        }

        internal bool TryDeleteRecipe(WaxProductState state, WaxProductTransactions transactions, int index)
        {
            if (state == null || transactions == null) return false;

            long txId = state.NextTransactionId++;
            bool committed = WaxRecipeBook.TryDeleteRecipe(state, transactions, txId, index);
            if (!committed && !state.IsCommitted(txId))
                state.NextTransactionId = txId;
            return committed;
        }

        internal static string FormatHex(Color linearColor) => WaxColorHsv.FormatHex(linearColor);

        private static bool IsValidComponent(float value) => value >= 0f && value <= 1f;
    }
}
