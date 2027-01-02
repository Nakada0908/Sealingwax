using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace Sealingwax.Prototype
{
    internal enum WaxPieceLocation { Hand, Displayed }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxFinishedPiece
    {
        internal const int SnapshotResolution = 64;
        internal const float SnapshotSizeMm = WaxStampHeightfield.Diameter;
        private const float HeightUnitMm = 0.01f;
        private const int CellCount = SnapshotResolution * SnapshotResolution;
        private static readonly WaxPenColor[] AllPenColors = (WaxPenColor[])Enum.GetValues(typeof(WaxPenColor));

        internal long PieceId;
        internal string HeadId;
        internal float SizeMm;
        internal WaxColorTotals ColourTotals;
        [JsonProperty(Required = Required.Default)] internal long ParticleCount;
        // 解像度ごとに異なる1粒子の質量を、溶かし戻し時に復元する。
        [System.ComponentModel.DefaultValue(WaxBeadMelting.ParticlesPerBead)]
        [JsonProperty(Required = Required.Default, DefaultValueHandling = DefaultValueHandling.Populate)]
        internal int PortionsPerBead = WaxBeadMelting.ParticlesPerBead;
        internal int MarbleSeed;
        internal WaxGlitterKind GlitterKind;
        [JsonProperty(Required = Required.Default)] internal long GlitterUnits;
        [JsonProperty(Required = Required.Default)] internal Dictionary<WaxKind, decimal> KindRatios;
        [JsonProperty(Required = Required.Default)] internal WaxPenColor? PenColor;
        [JsonProperty(Required = Required.Default)] internal string HeightMapBase64;
        [JsonProperty(Required = Required.Default)] internal string PenMapBase64;
        [JsonProperty(Required = Required.Default)] internal WaxPiecePaintData PaintData;
        internal WaxPieceLocation Location;
        internal long CreatedSeq;

        internal bool HasPaintStrokes => PaintData != null && PaintData.HasStrokes;

        internal void CaptureAppearance(WaxFormedStamp formed, WaxFreehandSurfacePicker surface)
        {
            var heights = new byte[CellCount * 2];
            for (int z = 0; z < SnapshotResolution; z++)
            for (int x = 0; x < SnapshotResolution; x++)
            {
                var local = new Vector2(x + 0.5f, z + 0.5f) * (SizeMm / SnapshotResolution)
                    - Vector2.one * (SizeMm * 0.5f);
                float fill = WaxStampHeightfield.Sample(formed.LocalFill, local);
                float height = fill > 0f
                    ? formed.Plane.y + formed.Plane.z * local.x
                        + Mathf.Min(WaxStampHeightfield.Sample(formed.Heightfield, local), fill)
                    : surface.SampleHeightLocal(local.x, local.y);
                // 面のない位置は 0。各行は X 順、行の並びは Z 順で、下位バイトを先に格納する。
                ushort units = (ushort)Mathf.Clamp(Mathf.RoundToInt(height / HeightUnitMm), 0, ushort.MaxValue);
                int index = (z * SnapshotResolution + x) * 2;
                heights[index] = (byte)units;
                heights[index + 1] = (byte)(units >> 8);
            }
            HeightMapBase64 = Convert.ToBase64String(heights);
            PaintData = surface != null && surface.IsValid ? WaxPiecePaintData.CreateUnpainted(surface) : null;
            PenColor = null;
            PenMapBase64 = Convert.ToBase64String(new byte[CellCount * 4]);
        }

        internal void SyncPaintFromLayer(WaxFreehandPenLayer penLayer)
        {
            PaintData ??= new WaxPiecePaintData();
            PaintData.ApplyPenLayer(penLayer);
            var paint = new byte[CellCount * 4];
            PenColor = penLayer != null && penLayer.HasStrokes ? CapturePaintLocal(penLayer, paint) : null;
            PenMapBase64 = Convert.ToBase64String(paint);
        }

        internal void ClearPaint()
        {
            PaintData?.ClearPaint();
            PenColor = null;
            PenMapBase64 = Convert.ToBase64String(new byte[CellCount * 4]);
        }

        private static WaxPenColor? CapturePaintLocal(WaxFreehandPenLayer pen, byte[] paint)
        {
            const int pitch = (int)(SnapshotSizeMm / WaxFreehandPenLayer.TexelSize) / SnapshotResolution;
            const int resolution = WaxFreehandPenLayer.Resolution;
            var lowerLeft = Vector2.one * (WaxFreehandPenLayer.HalfExtent - SnapshotSizeMm * 0.5f);
            int left = Mathf.RoundToInt(lowerLeft.x / WaxFreehandPenLayer.TexelSize);
            int bottom = Mathf.RoundToInt(lowerLeft.y / WaxFreehandPenLayer.TexelSize);
            var pixels = pen.Texture.GetRawTextureData<Color32>();
            Vector3 weightedRgb = Vector3.zero;
            int totalCoverage = 0;
            for (int z = 0; z < SnapshotResolution; z++)
            for (int x = 0; x < SnapshotResolution; x++)
            {
                Vector3 rgb = Vector3.zero;
                int alpha = 0;
                for (int dz = 0; dz < pitch; dz++)
                for (int dx = 0; dx < pitch; dx++)
                {
                    int px = left + x * pitch + dx;
                    int pz = bottom + z * pitch + dz;
                    if (px < 0 || px >= resolution || pz < 0 || pz >= resolution) continue;
                    Color32 pixel = pixels[pz * resolution + px];
                    rgb += new Vector3(pixel.r, pixel.g, pixel.b);
                    alpha += pixel.a;
                }
                int coverage = Mathf.RoundToInt(alpha / (float)(pitch * pitch));
                if (coverage == 0) continue;
                // ペン層は乗算済み RGB。セル内の合計をアルファ合計で割って塗布色に戻す。
                rgb *= 255f / alpha;
                int index = (z * SnapshotResolution + x) * 4;
                paint[index] = (byte)Mathf.RoundToInt(rgb.x);
                paint[index + 1] = (byte)Mathf.RoundToInt(rgb.y);
                paint[index + 2] = (byte)Mathf.RoundToInt(rgb.z);
                paint[index + 3] = (byte)coverage;
                weightedRgb += new Vector3(paint[index], paint[index + 1], paint[index + 2]) * coverage;
                totalCoverage += coverage;
            }
            if (totalCoverage == 0) return null;
            Vector3 mean = weightedRgb / (255f * totalCoverage);
            float bestDistance = float.MaxValue;
            WaxPenColor best = WaxPenColor.Gold;
            foreach (WaxPenColor color in AllPenColors)
            {
                float distance = (WaxFreehandPenLayer.ColorRgb(color) - mean).sqrMagnitude;
                if (distance >= bestDistance) continue;
                bestDistance = distance;
                best = color;
            }
            return best;
        }

        // 項目233以前の完成品にはマップがない。復元した配列の添字は [z, x]。
        internal static float[,] RestoreHeightMap(string base64)
        {
            if (base64 == null) return null;
            byte[] bytes = Convert.FromBase64String(base64);
            if (bytes.Length != CellCount * 2) throw new FormatException("高さマップの長さが不正です。");
            var heights = new float[SnapshotResolution, SnapshotResolution];
            for (int z = 0; z < SnapshotResolution; z++)
            for (int x = 0; x < SnapshotResolution; x++)
            {
                int index = (z * SnapshotResolution + x) * 2;
                heights[z, x] = (bytes[index] | (bytes[index + 1] << 8)) * HeightUnitMm;
            }
            return heights;
        }

        internal static Color32[,] RestorePenMap(string base64)
        {
            if (base64 == null) return null;
            byte[] bytes = Convert.FromBase64String(base64);
            if (bytes.Length != CellCount * 4) throw new FormatException("ペンマップの長さが不正です。");
            var paint = new Color32[SnapshotResolution, SnapshotResolution];
            for (int z = 0; z < SnapshotResolution; z++)
            for (int x = 0; x < SnapshotResolution; x++)
            {
                int index = (z * SnapshotResolution + x) * 4;
                paint[z, x] = new Color32(bytes[index], bytes[index + 1], bytes[index + 2], bytes[index + 3]);
            }
            return paint;
        }

        internal static WaxGlitterKind DominantGlitterKind(long gold, long silver, long aurora)
        {
            if (gold <= 0 && silver <= 0 && aurora <= 0) return WaxGlitterKind.None;
            if (gold >= silver && gold >= aurora) return WaxGlitterKind.Gold;
            return silver >= aurora ? WaxGlitterKind.Silver : WaxGlitterKind.Aurora;
        }

        internal void RecordGlitter(Vector3Int[] units, Vector3Int extra = default)
        {
            long gold = extra.x, silver = extra.y, aurora = extra.z;
            foreach (var amount in units)
            {
                gold += amount.x;
                silver += amount.y;
                aurora += amount.z;
            }
            GlitterUnits = gold + silver + aurora;
            // 混色時は最多の種類を記録し、同量なら金・銀・オーロラの順に優先する。
            GlitterKind = DominantGlitterKind(gold, silver, aurora);
        }

        internal void RecordKinds(IReadOnlyDictionary<WaxKind, int> kindCounts)
        {
            if (kindCounts == null)
            {
                KindRatios = null;
                return;
            }
            long total = 0;
            foreach (var pair in kindCounts)
            {
                if (pair.Value > 0 && Enum.IsDefined(typeof(WaxKind), pair.Key))
                    total += pair.Value;
            }
            if (total == 0)
            {
                KindRatios = null;
                return;
            }
            var ratios = new Dictionary<WaxKind, decimal>();
            foreach (var pair in kindCounts)
            {
                if (pair.Value <= 0 || !Enum.IsDefined(typeof(WaxKind), pair.Key)) continue;
                ratios[pair.Key] = pair.Value / (decimal)total;
            }
            KindRatios = ratios;
        }
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxRecipe
    {
        internal string Name;
        internal WaxColorTotals ColourTotals;
        [JsonProperty(Required = Required.Default)] internal long ParticleCount;
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxRequestProgress
    {
        internal string CurrentRequestId = "";
        internal HashSet<string> ClearedRequestIds = new();
        internal HashSet<string> UnlockedFeatureIds = new();
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxRandomShopSlotState
    {
        internal long DayIndex;
        internal int SlotIndex;
        internal bool Sold;
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxDailyLineupRecord
    {
        internal string CategoryId = "";
        internal long DayIndex;
        internal List<string> ItemIds = new();

        [System.Runtime.Serialization.OnDeserialized]
        private void OnDeserialized(System.Runtime.Serialization.StreamingContext context)
            => ItemIds ??= new();
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxRandomShopState
    {
        internal List<string> AssortmentIds = new();
        internal int RemainingSets;
        internal int GameDay;
        [JsonProperty(Required = Required.Default)] internal List<WaxRandomShopSlotState> Slots = new();
        [JsonProperty(Required = Required.Default)] internal List<WaxDailyLineupRecord> DailyLineups = new();

        // 旧セーブや null 値を含む JSON の復元時に Slots / DailyLineups が null になる場合へ備える。
        [System.Runtime.Serialization.OnDeserialized]
        private void OnDeserialized(System.Runtime.Serialization.StreamingContext context)
        {
            Slots ??= new();
            DailyLineups ??= new();
        }
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxMouldCastSession
    {
        internal string ShapeId = WaxShopCatalog.ShapeId;
        internal decimal AmountGrams;
        internal WaxColorTotals ColourTotals;
        internal Dictionary<WaxKind, decimal> KindRatios;
        internal WaxGlitterKind GlitterKind;
        internal long GlitterUnits;
        internal int PieceCount;
    }

    [JsonObject(MemberSerialization.Fields, ItemRequired = Required.Always)]
    internal sealed class WaxProductState
    {
        internal long MoneyYen;
        [JsonProperty(Required = Required.Default)] internal long SaleRollCounter;
        internal List<WaxLot> Lots = new();
        [JsonProperty(Required = Required.Default)] internal long LotUseCounter;
        [JsonProperty(Required = Required.Default)] internal WaxLot WorkshopBatch;
        [JsonProperty(Required = Required.Default)] internal bool WorkshopBatchLoaded;
        [JsonProperty(Required = Required.Default)] internal Dictionary<WaxGlitterKind, decimal> GlitterStockGrams = new();
        internal List<WaxFinishedPiece> FinishedPieces = new();
        internal HashSet<string> UnlockedColourIds = new();
        internal HashSet<string> OwnedHeadIds = new();
        [JsonProperty(Required = Required.Default)] internal HashSet<int> OwnedToolNumbers = new();
        internal string EquippedHeadId = "";
        internal HashSet<string> OwnedMouldIds = new();
        [JsonProperty(Required = Required.Default)] internal WaxMouldCastSession CastSession;
        [JsonProperty(Required = Required.Default)] internal HashSet<string> OwnedFurnaceIds = new() { WaxFurnaceCatalog.DefaultFurnaceId };
        [JsonProperty(Required = Required.Default)] internal string EquippedFurnaceId = WaxFurnaceCatalog.DefaultFurnaceId;
        [JsonProperty(Required = Required.Default)] internal string EquippedSpoonId = WaxSpoonModelCatalog.DefaultId;
        [JsonProperty(Required = Required.Default)] internal string EquippedHandleId = WaxHandleModelCatalog.DefaultId;
        [JsonProperty(Required = Required.Default)] internal string EquippedMatId = WaxMatModelCatalog.DefaultId;
        internal WaxRequestProgress RequestProgress = new();
        internal bool TutorialCompleted;
        [JsonProperty(Required = Required.Default)] internal long GameTimeSeconds;
        [System.ComponentModel.DefaultValue(true)]
        [JsonProperty(Required = Required.Default, DefaultValueHandling = DefaultValueHandling.Populate)]
        internal bool ClockRunning = true;
        [JsonProperty(Required = Required.Default)] internal WaxScreenId CurrentScreen;
        [JsonProperty(Required = Required.Default)] internal bool ShowCustomerPreferenceDebug;
        internal WaxRandomShopState RandomShopState = new();
        internal bool FirstGrantDone;
        internal long NextLotId = 1;
        internal long NextPieceId = 1;
        internal long NextTransactionId = 1;

        [JsonProperty("Recipes")] private List<WaxRecipe> recipes = new();
        internal IReadOnlyList<WaxRecipe> Recipes => recipes;

        internal bool TryInitializeNewGame(WaxProductTransactions transactions)
        {
            if (UnlockedColourIds.Contains("red")) return false;
            return transactions.TryCommitNextWithGrant(
                (transaction, id) => WaxTutorial.TryInitializeNewGame(this, transaction, id),
                () =>
                {
                    foreach (string colourId in WaxTutorial.InitialColourIds)
                        WaxShopPurchase.AddColourLot(this, colourId, WaxShopCatalog.ShapeId,
                            WaxShopCatalog.Kind, WaxFreeRefill.WorkPieces);
                });
        }

        internal bool TryAddRecipe(WaxRecipe recipe)
        {
            if (recipes.Count >= WaxRecipeBook.MaxRecipes) return false;
            recipes.Add(recipe);
            return true;
        }

        internal bool TryRemoveRecipeAt(int index)
        {
            if (index < 0 || index >= recipes.Count) return false;
            recipes.RemoveAt(index);
            return true;
        }

        internal WaxLot FindLot(long lotId)
        {
            for (int i = 0; i < Lots.Count; i++)
                if (Lots[i].LotId == lotId) return Lots[i];
            return null;
        }

        internal WaxFinishedPiece FindPiece(long pieceId)
        {
            for (int i = 0; i < FinishedPieces.Count; i++)
                if (FinishedPieces[i].PieceId == pieceId) return FinishedPieces[i];
            return null;
        }

        internal long AddOrMergeLot(WaxLot candidate)
        {
            for (int i = 0; i < Lots.Count; i++)
                if (Lots[i].Add(candidate)) return Lots[i].LotId;
            Lots.Add(candidate);
            return candidate.LotId;
        }

        internal void AddOrMergeNewLot(WaxLot candidate)
        {
            for (int i = 0; i < Lots.Count; i++)
                if (Lots[i].Add(candidate)) return;
            Lots.Add(candidate);
            NextLotId++;
        }

        // 確定順に直近512件を保持する。範囲外になった古いIDは呼び出し側で再利用しない。
        [JsonProperty("CommittedTransactionIds")] private List<long> committedTransactionIds = new();

        internal bool IsCommitted(long transactionId) => committedTransactionIds.Contains(transactionId);

        internal void RecordCommit(long transactionId)
        {
            committedTransactionIds.Add(transactionId);
            if (committedTransactionIds.Count > 512) committedTransactionIds.RemoveAt(0);
        }

        internal decimal GetGlitterStockGrams(WaxGlitterKind kind)
            => GlitterStockGrams != null && GlitterStockGrams.TryGetValue(kind, out decimal grams) ? grams : 0m;

        // 旧セーブや null／空コレクションを含む JSON の復元時に、在庫・所持フィールドを補完する。
        [System.Runtime.Serialization.OnDeserialized]
        private void OnDeserialized(System.Runtime.Serialization.StreamingContext context)
        {
            GlitterStockGrams ??= new();
            OwnedToolNumbers ??= new();
            OwnedFurnaceIds ??= new();
            if (OwnedFurnaceIds.Count == 0)
            {
                OwnedFurnaceIds.Add(WaxFurnaceCatalog.DefaultFurnaceId);
                if (string.IsNullOrEmpty(EquippedFurnaceId))
                    EquippedFurnaceId = WaxFurnaceCatalog.DefaultFurnaceId;
            }
            EquippedFurnaceId ??= "";
            EquippedSpoonId = WaxSpoonModelCatalog.EquippedModel(this).Id;
            EquippedHandleId = WaxHandleModelCatalog.EquippedModel(this).Id;
            EquippedMatId = WaxMatModelCatalog.EquippedModel(this).Id;
        }
    }
}
