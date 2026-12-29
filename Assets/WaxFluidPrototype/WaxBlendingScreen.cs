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

    // 調合専用画面の一時 UI 状態と既存ドメインへの結線。WaxProductState には一時状態を混ぜない。
    internal sealed class WaxBlendingSession
    {
        private readonly Dictionary<long, decimal> selectedGramsByLotId = new();

        internal string SelectedShapeId { get; private set; } = WaxShopCatalog.ShapeId;
        internal Color TargetColor { get; private set; } = WaxParticleColor.Red;
        internal int GuidePieces { get; private set; } = WaxBeadMelting.BeadsPerBatch;
        internal int CustomColourPieces { get; private set; } = WaxBeadMelting.BeadsPerBatch;
        internal WaxBlendGuideResult LastGuide { get; private set; }
        internal string StatusMessage { get; set; } = "";

        internal int SelectedLotCount => selectedGramsByLotId.Count;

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
                selectedGramsByLotId.Remove(lotId);
                return true;
            }

            decimal clamped = grams > lot.AmountGrams ? lot.AmountGrams : grams;
            selectedGramsByLotId[lotId] = clamped;
            return true;
        }

        internal bool ToggleLot(WaxProductState state, long lotId)
        {
            if (state == null) return false;
            if (selectedGramsByLotId.Remove(lotId)) return true;

            WaxLot lot = state.FindLot(lotId);
            if (lot == null || lot.AmountGrams <= 0m) return false;

            decimal defaultGrams = lot.AmountGrams < WaxBeadMelting.GramsPerBead
                ? lot.AmountGrams
                : WaxBeadMelting.GramsPerBead;
            selectedGramsByLotId[lotId] = defaultGrams;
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
            selectedGramsByLotId[lotId] = lot.AmountGrams;
            return true;
        }

        internal void ClearSelection() => selectedGramsByLotId.Clear();

        internal void PruneSelection(WaxProductState state)
        {
            if (state == null)
            {
                selectedGramsByLotId.Clear();
                return;
            }
            if (selectedGramsByLotId.Count == 0) return;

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
                selectedGramsByLotId.Remove(toRemove[i]);
            for (int i = 0; i < toClamp.Count; i++)
                selectedGramsByLotId[toClamp[i].Key] = toClamp[i].Value;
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
