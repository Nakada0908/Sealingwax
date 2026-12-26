using System.Collections.Generic;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal static class WaxRecipeBook
    {
        internal const int MaxRecipes = 10;

        internal static bool TrySaveRecipe(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string name, WaxColorTotals colourTotals, long particleCount)
        {
            if (string.IsNullOrWhiteSpace(name) || particleCount <= 0 || colourTotals.IsZero ||
                colourTotals.R < 0 || colourTotals.G < 0 || colourTotals.B < 0) return false;

            return transactions.TryCommit(transactionId, () => state.TryAddRecipe(new WaxRecipe
            {
                Name = name,
                ColourTotals = colourTotals,
                ParticleCount = particleCount
            }));
        }

        internal static bool TrySaveColourRecipe(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, string name, Color colour, int totalPieces)
        {
            if (totalPieces < 1 || !Valid(colour.r) || !Valid(colour.g) ||
                !Valid(colour.b) || !Valid(colour.a)) return false;

            long particleCount = (long)WaxBeadMelting.ParticlesPerBead * totalPieces;
            var totals = WaxColorTotals.FromUnits(WaxParticleColor.ToUnits(colour), particleCount);
            return TrySaveRecipe(state, transactions, transactionId, name, totals, particleCount);
        }

        private static bool Valid(float value) => value >= 0f && value <= 1f;

        internal static bool TryDeleteRecipe(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, int index)
        {
            return transactions.TryCommit(transactionId, () =>
            {
                if (index < 0 || index >= state.Recipes.Count) return false;
                ((IList<WaxRecipe>)state.Recipes).RemoveAt(index);
                return true;
            });
        }

        internal static bool TryRenameRecipe(WaxProductState state, WaxProductTransactions transactions,
            long transactionId, int index, string newName)
        {
            if (string.IsNullOrWhiteSpace(newName)) return false;
            return transactions.TryCommit(transactionId, () =>
            {
                if (index < 0 || index >= state.Recipes.Count) return false;
                state.Recipes[index].Name = newName;
                return true;
            });
        }

        internal static bool TryApplyRecipe(WaxProductState state, int index, int totalPieces,
            out WaxBlendGuideResult guide)
        {
            guide = null;
            if (state == null || index < 0 || index >= state.Recipes.Count) return false;
            var recipe = state.Recipes[index];
            if (recipe.ParticleCount <= 0) return false;

            var target = recipe.ColourTotals.MeanColor(recipe.ParticleCount);
            return WaxBlendGuide.FindGuide(state, target, totalPieces, out guide);
        }
    }
}
