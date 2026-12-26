#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxRecipeBookChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("色レシピの管理", 0f) == true) yield break;

            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                string path = Path.Combine(directory, WaxProductSave.FileName);
                var save = new WaxProductSave(path);
                var state = new WaxProductState { UnlockedColourIds = { "orange", "red" } };
                var transactions = new WaxProductTransactions(state, save);
                CheckSaveAndApply(state, transactions);
                onJudgmentLine?.Invoke("PASS 238d 色と色合計からの保存・適用と再送の拒否");
                CheckPersistence(path);
                onJudgmentLine?.Invoke("PASS 238d 保存・読込と旧形式のレシピ");
                CheckEditing(state, transactions);
                onJudgmentLine?.Invoke("PASS 238d 上限・削除・名前変更と不正入力の拒否");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
            yield return null;
        }

        private static void CheckSaveAndApply(WaxProductState state, WaxProductTransactions transactions)
        {
            var orange = WaxParticleColor.Orange;
            long count = 5L * WaxBeadMelting.ParticlesPerBead;
            var totals = WaxColorTotals.FromUnits(WaxParticleColor.ToUnits(orange), count);
            Require(WaxRecipeBook.TrySaveColourRecipe(state, transactions, 1, "橙", orange, 5) &&
                state.Recipes.Count == 1, "238d 色レシピを保存できません。");
            CheckRecipe(state.Recipes[0], "橙", totals, count);
            Require(!WaxRecipeBook.TrySaveColourRecipe(state, transactions, 1, "橙", orange, 5) &&
                state.Recipes.Count == 1, "238d 再送でレシピが重複しました。");

            var red = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 3);
            Require(WaxRecipeBook.TrySaveRecipe(state, transactions, 2, "赤", red, 3),
                "238d 色合計から保存できません。");
            string before = WaxProductSave.Snapshot(state);
            Require(WaxRecipeBook.TryApplyRecipe(state, 0, 5, out var guide), "238d 橙のレシピを適用できません。");
            var predicted = guide.PredictedColour;
            var difference = new Vector3(predicted.r - orange.r, predicted.g - orange.g, predicted.b - orange.b);
            Require(difference.sqrMagnitude <= WaxBlendGuide.Tolerance * WaxBlendGuide.Tolerance,
                "238d 橙の予測色が許容範囲外です。");
            Require(WaxRecipeBook.TryApplyRecipe(state, 1, 2, out var direct) &&
                direct.ColourDifference <= WaxBlendGuide.Tolerance && direct.Steps[0].Pieces == 2,
                "238d 色合計から保存したレシピを適用できません。");
            Require(!WaxRecipeBook.TryApplyRecipe(state, -1, 5, out _) &&
                !WaxRecipeBook.TryApplyRecipe(state, 2, 5, out _) &&
                !WaxRecipeBook.TryApplyRecipe(state, 0, 0, out _) &&
                before == WaxProductSave.Snapshot(state), "238d 適用時の入力検証または状態保持が不一致です。");
        }

        private static void CheckRecipe(WaxRecipe recipe, string name, WaxColorTotals totals, long count)
        {
            Require(recipe.Name == name && recipe.ColourTotals == totals && recipe.ParticleCount == count,
                "238d レシピの名前・色合計・粒子数が不一致です。");
        }

        private static void CheckPersistence(string path)
        {
            var loaded = new WaxProductSave(path).Load();
            long count = 5L * WaxBeadMelting.ParticlesPerBead;
            var totals = WaxColorTotals.FromUnits(WaxParticleColor.ToUnits(WaxParticleColor.Orange), count);
            Require(loaded.Recipes.Count == 2, "238d 読込後のレシピ件数が不一致です。");
            CheckRecipe(loaded.Recipes[0], "橙", totals, count);
            CheckRecipe(loaded.Recipes[1], "赤", WaxColorTotals.FromUnits(WaxParticleColor.RedUnits, 3), 3);

            var json = JObject.Parse(File.ReadAllText(path));
            foreach (JObject recipe in json["State"]["Recipes"]) recipe.Remove("ParticleCount");
            string legacyPath = Path.Combine(Path.GetDirectoryName(path), "legacy.json");
            File.WriteAllText(legacyPath, json.ToString());
            var legacy = new WaxProductSave(legacyPath).Load();
            Require(legacy.Recipes.Count == 2, "238d 旧形式のレシピを読み込めません。");
            CheckRecipe(legacy.Recipes[0], "橙", totals, 0);
            Require(!WaxRecipeBook.TryApplyRecipe(legacy, 0, 5, out _), "238d 旧形式のレシピを適用しました。");
        }

        private static void CheckEditing(WaxProductState state, WaxProductTransactions transactions)
        {
            var red = WaxColorTotals.FromUnits(WaxParticleColor.RedUnits);
            foreach (string name in new[] { null, "", "  " })
            {
                Require(!WaxRecipeBook.TrySaveRecipe(state, transactions, 3, name, red, 1) &&
                    !WaxRecipeBook.TryRenameRecipe(state, transactions, 3, 0, name), "238d 空名を受け付けました。");
            }
            Require(!WaxRecipeBook.TrySaveRecipe(state, transactions, 3, "赤", WaxColorTotals.Zero, 1) &&
                !WaxRecipeBook.TrySaveRecipe(state, transactions, 3, "赤", new WaxColorTotals(1, -1, 1), 1) &&
                !WaxRecipeBook.TrySaveRecipe(state, transactions, 3, "赤", red, 0), "238d 不正な色合計・粒子数を受け付けました。");
            Require(!WaxRecipeBook.TrySaveColourRecipe(state, transactions, 3, "赤", WaxParticleColor.Red, 0) &&
                !WaxRecipeBook.TrySaveColourRecipe(state, transactions, 3, "赤", new Color(-1f, 0f, 0f), 1) &&
                !WaxRecipeBook.TrySaveColourRecipe(state, transactions, 3, "赤", new Color(1f, 2f, 0f), 1) &&
                !WaxRecipeBook.TrySaveColourRecipe(state, transactions, 3, "赤", new Color(1f, 0f, float.NaN), 1) &&
                !WaxRecipeBook.TrySaveColourRecipe(state, transactions, 3, "赤", new Color(1f, 0f, 0f, float.PositiveInfinity), 1),
                "238d 不正な色・粒数を受け付けました。");
            foreach (int index in new[] { -1, state.Recipes.Count })
            {
                Require(!WaxRecipeBook.TryDeleteRecipe(state, transactions, 3, index) &&
                    !WaxRecipeBook.TryRenameRecipe(state, transactions, 3, index, "赤"), "238d 範囲外の操作を受け付けました。");
            }

            Require(WaxRecipeBook.TryRenameRecipe(state, transactions, 3, 1, "深紅") &&
                state.Recipes[1].Name == "深紅", "238d 名前を変更できません。");
            for (int i = 2; i < WaxRecipeBook.MaxRecipes; i++)
                Require(WaxRecipeBook.TrySaveRecipe(state, transactions, i + 2, $"赤{i}", red, 1),
                    "238d 上限まで保存できません。");
            Require(state.Recipes.Count == 10 && !WaxRecipeBook.TrySaveRecipe(state, transactions, 12, "赤", red, 1),
                "238d 10件の上限が不一致です。");
            Require(WaxRecipeBook.TryDeleteRecipe(state, transactions, 12, 0) && state.Recipes.Count == 9 &&
                state.Recipes[0].Name == "深紅" && state.Recipes[1].Name == "赤2", "238d 削除後の件数・順序が不一致です。");
        }
    }
}
#endif
