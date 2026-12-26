using System.Collections.Generic;
using Newtonsoft.Json;

namespace Sealingwax.Prototype
{
    internal enum WaxPieceLocation { Hand, Displayed }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxFinishedPiece
    {
        internal long PieceId;
        internal string HeadId;
        internal float SizeMm;
        internal WaxColorTotals ColourTotals;
        internal int MarbleSeed;
        internal WaxGlitterKind GlitterKind;
        [JsonProperty(Required = Required.Default)] internal long GlitterUnits;
        [JsonProperty(Required = Required.Default)] internal WaxPenColor? PenColor;
        internal WaxPieceLocation Location;
        internal long CreatedSeq;

        internal void RecordGlitter(UnityEngine.Vector3Int[] units)
        {
            long gold = 0, silver = 0, aurora = 0;
            foreach (var amount in units)
            {
                gold += amount.x;
                silver += amount.y;
                aurora += amount.z;
            }
            GlitterUnits = gold + silver + aurora;
            // 混色時は最多の種類を記録し、同量なら金・銀・オーロラの順に優先する。
            if (GlitterUnits == 0) GlitterKind = WaxGlitterKind.None;
            else if (gold >= silver && gold >= aurora) GlitterKind = WaxGlitterKind.Gold;
            else if (silver >= aurora) GlitterKind = WaxGlitterKind.Silver;
            else GlitterKind = WaxGlitterKind.Aurora;
        }
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxRecipe
    {
        internal string Name;
        internal WaxColorTotals ColourTotals;
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxRequestProgress
    {
        internal string CurrentRequestId = "";
        internal HashSet<string> ClearedRequestIds = new();
        internal HashSet<string> UnlockedFeatureIds = new();
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxRandomShopState
    {
        internal List<string> AssortmentIds = new();
        internal int RemainingSets;
        internal int GameDay;
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxProductState
    {
        internal long MoneyYen;
        internal List<WaxLot> Lots = new();
        internal List<WaxFinishedPiece> FinishedPieces = new();
        internal HashSet<string> UnlockedColourIds = new();
        internal HashSet<string> OwnedHeadIds = new();
        internal string EquippedHeadId = "";
        internal HashSet<string> OwnedMouldIds = new();
        internal WaxRequestProgress RequestProgress = new();
        internal bool TutorialCompleted;
        internal WaxRandomShopState RandomShopState = new();
        internal bool FirstGrantDone;
        internal long NextLotId = 1;
        internal long NextPieceId = 1;
        internal long NextTransactionId = 1;

        [JsonProperty("Recipes")] private List<WaxRecipe> recipes = new();
        internal IReadOnlyList<WaxRecipe> Recipes => recipes;

        internal bool TryAddRecipe(WaxRecipe recipe)
        {
            if (recipes.Count >= 10) return false;
            recipes.Add(recipe);
            return true;
        }

        // 確定順に直近512件を保持する。範囲外になった古いIDは呼び出し側で再利用しない。
        [JsonProperty("CommittedTransactionIds")] private List<long> committedTransactionIds = new();

        internal bool IsCommitted(long transactionId) => committedTransactionIds.Contains(transactionId);

        internal void RecordCommit(long transactionId)
        {
            committedTransactionIds.Add(transactionId);
            if (committedTransactionIds.Count > 512) committedTransactionIds.RemoveAt(0);
        }
    }
}
