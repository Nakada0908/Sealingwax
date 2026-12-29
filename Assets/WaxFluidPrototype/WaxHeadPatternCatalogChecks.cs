#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    internal static class WaxHeadPatternCatalogChecks
    {
        internal static IEnumerable<object> RunCore(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("量産柄ヘッドのカタログと購入・装備", 0f) == true) yield break;

            CheckCatalog();
            onJudgmentLine?.Invoke("PASS 241b ヘッド193件と柄リソース190件の件数・重複");

            Require(WaxHeadCatalog.Find("pattern-001") == null &&
                WaxHeadCatalog.Find("pattern-003") == null &&
                WaxHeadCatalog.Find("pattern-011") == null &&
                WaxHeadCatalog.Find("pattern-hoshimachi-tsuki") != null &&
                WaxHeadCatalog.Find("pattern-goben-no-ume") != null &&
                WaxHeadCatalog.Find("pattern-tabibito-no-rashinban") != null,
                "241b 代表柄3点のヘッドIDが不一致です。");
            CheckPattern("pattern-002", "朝凪の山");
            CheckPattern("pattern-190", "風切るスケート"); // 289 で pattern-051〜190 を日本語名化したため更新
            onJudgmentLine?.Invoke("PASS 241b 代表柄3点と量産柄の先頭・末尾の検索");

            CheckPurchaseAndEquip();
            onJudgmentLine?.Invoke("PASS 241b pattern-002 の購入と装備");
            yield return null;
        }

        internal static IEnumerable<object> RunModelHeads(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("モデルヘッドの柄読み込みと装備切り替え", 0f) == true) yield break;
            var models = new[]
            {
                (id: "model-029", name: "蜂", depthMm: 0.60f),
                (id: "model-035", name: "ペガサス", depthMm: 0.60f),
                (id: "model-047", name: "バラ窓", depthMm: 0.56f),
            };
            var shader = AssetDatabase.LoadAssetAtPath<ComputeShader>("Assets/WaxFluidPrototype/WaxFluid.compute");
            Require(shader != null, "278 流体ソルバーが見つかりません。");
            using var fluid = new WaxFluidSimulation();
            fluid.Initialize(shader);
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            WaxStampHead generated = null;
            try
            {
                var state = new WaxProductState { MoneyYen = 2700 };
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var transactions = new WaxProductTransactions(state, save);
                foreach (var model in models)
                {
                    var head = WaxHeadCatalog.Find(model.id);
                    Require(head != null && head.DisplayName == model.name && head.PatternResource == model.id &&
                        head.RadiusMm == WaxStampHeightfield.Radius && head.PriceYen == 900 && !head.IsDefaultOwned,
                        $"278 ヘッド定義が不一致です: {model.id}");
                    Require(WaxHeadPurchase.TryBuyHead(state, transactions, state.NextTransactionId++, model.id) &&
                        state.OwnedHeadIds.Contains(model.id) &&
                        WaxHeadPurchase.TryEquipHead(state, transactions, state.NextTransactionId++, model.id) &&
                        WaxHeadCatalog.EquippedDefinition(state) == head,
                        $"278 購入・所持・装備に失敗しました: {model.id}");

                    var stamp = WaxHeadPatternLoader.LoadPatternHead(head, out var nextGenerated);
                    try
                    {
                        Require(stamp != null && WaxStampHeightfield.IsCompatible(stamp.Heightfield),
                            $"278 柄を読み込めません: {model.id}");
                        CheckModelDimensions(stamp, model.depthMm);
                        fluid.SetStampMode(WaxStampMode.Product, stamp);
                        Require(fluid.ActiveStampHead == stamp && fluid.ActiveStampHeightfield == stamp.Heightfield,
                            $"278 成形用のヘッドを切り替えられません: {model.id}");
                    }
                    finally
                    {
                        WaxStampHead.DestroyGenerated(generated);
                        generated = nextGenerated;
                    }
                    onJudgmentLine?.Invoke($"PASS 278 {model.name} 柄読み込み・寸法・購入・装備切り替え");
                    yield return null;
                }
            }
            finally
            {
                WaxStampHead.DestroyGenerated(generated);
                Directory.Delete(directory, true);
            }
        }

        private static void CheckModelDimensions(WaxStampHead stamp, float expectedDepthMm)
        {
            const float tolerance = WaxStampHeightfield.DepthUnit;
            Require(stamp.MaximumDepth > 0f && stamp.MaximumDepth <= WaxHeadPatternData.PatternMaxDepthMm + tolerance &&
                Mathf.Abs(stamp.MaximumDepth - expectedDepthMm) <= tolerance,
                $"278 最大深さが不一致です: {stamp.DisplayName} {stamp.MaximumDepth}mm");

            const int size = WaxStampHeightfield.Size;
            const float radius = WaxStampHeightfield.Radius;
            var pixels = stamp.Heightfield.GetPixelData<ushort>(0);
            for (int z = 0; z < size; z++)
            for (int x = 0; x < size; x++)
            {
                if (pixels[z * size + x] != 0 && WaxStampHeightfield.TexelCenter(x, z).sqrMagnitude >= radius * radius)
                    throw new InvalidDataException($"278 柄が半径の外にあります: {stamp.DisplayName} ({x}, {z})");
            }
        }

        private static void CheckCatalog()
        {
            Require(WaxHeadCatalog.Original.Count == 193, "241b ヘッドの総数が193件ではありません。");
            var headIds = new HashSet<string>();
            var resources = new HashSet<string>();
            foreach (var head in WaxHeadCatalog.Original)
            {
                Require(headIds.Add(head.HeadId), $"241b ヘッドIDが重複しています: {head.HeadId}");
                if (string.IsNullOrEmpty(head.PatternResource)) continue;
                Require(resources.Add(head.PatternResource), $"241b 柄リソースが重複しています: {head.PatternResource}");
            }
            Require(resources.Count == 190, "241b 柄リソースの総数が190件ではありません。");
        }

        private static void CheckPattern(string slug, string displayName)
        {
            var head = WaxHeadCatalog.Find(slug);
            Require(head != null && head.DisplayName == displayName && head.PatternResource == slug &&
                head.RadiusMm == 12.5f && head.PriceYen == 1500 && !head.IsDefaultOwned,
                $"241b {slug} のヘッド定義が不一致です。");
        }

        private static void CheckPurchaseAndEquip()
        {
            const string headId = "pattern-002";
            string directory = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);
            try
            {
                var save = new WaxProductSave(Path.Combine(directory, WaxProductSave.FileName));
                var state = new WaxProductState { MoneyYen = 1500 };
                var transactions = new WaxProductTransactions(state, save);
                Require(WaxHeadPurchase.TryBuyHead(state, transactions, 1, headId) &&
                    state.MoneyYen == 0 && state.OwnedHeadIds.Contains(headId),
                    "241b pattern-002 の購入に失敗しました。");
                Require(WaxHeadPurchase.TryEquipHead(state, transactions, 2, headId) &&
                    state.EquippedHeadId == headId && WaxHeadCatalog.EquippedDefinition(state).HeadId == headId,
                    "241b pattern-002 の装備に失敗しました。");
            }
            finally
            {
                Directory.Delete(directory, true);
            }
        }

        internal static IEnumerable<object> RunDomeHalfSplit(Action<string> onJudgmentLine,
            Func<string, float, bool> reportProgress)
        {
            if (reportProgress?.Invoke("塗りつぶし柄の半数ドーム化とフラット維持", 0f) == true) yield break;

            var domeSamples = new[]
            {
                "pattern-021", "pattern-025", "pattern-051",
                "pattern-103", "pattern-131", "pattern-181",
            };
            var flatSamples = new[]
            {
                "pattern-022", "pattern-026", "pattern-052",
                "pattern-104", "pattern-132", "pattern-182",
            };

            const float tolerance = WaxStampHeightfield.DepthUnit;
            for (int i = 0; i < domeSamples.Length; i++)
            {
                string id = domeSamples[i];
                if (reportProgress?.Invoke($"ドーム確認: {id}", (float)i / 14f) == true) yield break;
                var head = WaxHeadCatalog.Find(id);
                Require(head != null, $"307 ヘッド定義が見つかりません: {id}");
                WaxStampHead generated = null;
                try
                {
                    var stamp = WaxHeadPatternLoader.LoadPatternHead(head, out generated);
                    Require(stamp != null && WaxStampHeightfield.IsCompatible(stamp.Heightfield),
                        $"307 柄を読み込めません: {id}");
                    Require(stamp.MaximumDepth >= 0.55f &&
                        stamp.MaximumDepth <= WaxHeadPatternData.PatternMaxDepthMm + tolerance,
                        FormattableString.Invariant($"307 ドーム柄の最大深さが範囲外です: {id} max={stamp.MaximumDepth:F4}mm"));
                    CheckWithinHeadRadius(stamp, id);
                    var profile = MeasureHeightfieldProfile(stamp);
                    Require(profile.EdgeCount > 0 && profile.ShoulderCount > 0 && profile.CenterCount > 0,
                        $"307 ドーム柄の領域サンプルが不足しています: {id}");
                    Require(profile.CenterMean > profile.ShoulderMean + 0.05f &&
                        profile.ShoulderMean > profile.EdgeMean + 0.05f &&
                        profile.CenterMean - profile.EdgeMean >= 0.25f &&
                        profile.EdgeMean <= 0.30f &&
                        profile.FlatInteriorFraction < 0.80f,
                        FormattableString.Invariant(
                            $"307 ドーム性が不足しています: {id} edge={profile.EdgeMean:F3} shld={profile.ShoulderMean:F3} ctr={profile.CenterMean:F3} flat={profile.FlatInteriorFraction:F3}"));
                }
                finally
                {
                    WaxStampHead.DestroyGenerated(generated);
                }
                yield return null;
            }
            onJudgmentLine?.Invoke("PASS 307 ドーム化代表6件で中心ほど深く輪郭で浅いドーム断面を確認");

            for (int i = 0; i < flatSamples.Length; i++)
            {
                string id = flatSamples[i];
                if (reportProgress?.Invoke($"フラット確認: {id}", (float)(6 + i) / 14f) == true) yield break;
                var head = WaxHeadCatalog.Find(id);
                Require(head != null, $"307 ヘッド定義が見つかりません: {id}");
                WaxStampHead generated = null;
                try
                {
                    var stamp = WaxHeadPatternLoader.LoadPatternHead(head, out generated);
                    Require(stamp != null && WaxStampHeightfield.IsCompatible(stamp.Heightfield),
                        $"307 柄を読み込めません: {id}");
                    Require(stamp.MaximumDepth >= 0.55f &&
                        stamp.MaximumDepth <= WaxHeadPatternData.PatternMaxDepthMm + tolerance,
                        FormattableString.Invariant($"307 フラット柄の最大深さが範囲外です: {id} max={stamp.MaximumDepth:F4}mm"));
                    CheckWithinHeadRadius(stamp, id);
                    var profile = MeasureHeightfieldProfile(stamp);
                    Require(profile.EdgeCount > 0 && profile.ShoulderCount > 0 && profile.CenterCount > 0,
                        $"307 フラット柄の領域サンプルが不足しています: {id}");
                    Require(Mathf.Abs(profile.CenterMean - profile.ShoulderMean) <= 0.02f &&
                        profile.ShoulderMean >= 0.95f * profile.MaxDepthMm &&
                        profile.CenterMean >= 0.95f * profile.MaxDepthMm &&
                        profile.FlatInteriorFraction >= 0.95f,
                        FormattableString.Invariant(
                            $"307 フラット台地状が維持されていません: {id} edge={profile.EdgeMean:F3} shld={profile.ShoulderMean:F3} ctr={profile.CenterMean:F3} flat={profile.FlatInteriorFraction:F3}"));
                }
                finally
                {
                    WaxStampHead.DestroyGenerated(generated);
                }
                yield return null;
            }
            onJudgmentLine?.Invoke("PASS 307 フラット維持代表6件で中心と縁（肩部）が同一の台地状を確認");

            foreach (var id in new[] { "pattern-002", "pattern-041" })
            {
                if (reportProgress?.Invoke($"非対象確認: {id}", 13f / 14f) == true) yield break;
                var head = WaxHeadCatalog.Find(id);
                Require(head != null, $"307 非対象ヘッド定義が見つかりません: {id}");
                WaxStampHead generated = null;
                try
                {
                    var stamp = WaxHeadPatternLoader.LoadPatternHead(head, out generated);
                    Require(stamp != null && WaxStampHeightfield.IsCompatible(stamp.Heightfield),
                        $"307 非対象柄を読み込めません: {id}");
                    Require(stamp.MaximumDepth > 0f &&
                        stamp.MaximumDepth <= WaxHeadPatternData.PatternMaxDepthMm + tolerance,
                        FormattableString.Invariant($"307 非対象柄の最大深さが範囲外です: {id} max={stamp.MaximumDepth:F4}mm"));
                    CheckWithinHeadRadius(stamp, id);
                    if (id == "pattern-041")
                    {
                        var profile = MeasureHeightfieldProfile(stamp);
                        Require(profile.MidDepthInteriorCount > 0,
                            "307 グレースケール柄（pattern-041）の中段深さが失われています。");
                    }
                }
                finally
                {
                    WaxStampHead.DestroyGenerated(generated);
                }
                yield return null;
            }
            onJudgmentLine?.Invoke("PASS 307 非対象（線画・グレースケール）の読み込みと維持");
        }

        private readonly struct HeightfieldProfile
        {
            internal readonly float MaxDepthMm;
            internal readonly float EdgeMean;
            internal readonly float ShoulderMean;
            internal readonly float CenterMean;
            internal readonly float FlatInteriorFraction;
            internal readonly int EdgeCount;
            internal readonly int ShoulderCount;
            internal readonly int CenterCount;
            internal readonly int MidDepthInteriorCount;

            internal HeightfieldProfile(
                float maxDepthMm,
                float edgeMean,
                float shoulderMean,
                float centerMean,
                float flatInteriorFraction,
                int edgeCount,
                int shoulderCount,
                int centerCount,
                int midDepthInteriorCount)
            {
                MaxDepthMm = maxDepthMm;
                EdgeMean = edgeMean;
                ShoulderMean = shoulderMean;
                CenterMean = centerMean;
                FlatInteriorFraction = flatInteriorFraction;
                EdgeCount = edgeCount;
                ShoulderCount = shoulderCount;
                CenterCount = centerCount;
                MidDepthInteriorCount = midDepthInteriorCount;
            }
        }

        private static void CheckWithinHeadRadius(WaxStampHead stamp, string id)
        {
            const int size = WaxStampHeightfield.Size;
            const float radiusSq = WaxStampHeightfield.Radius * WaxStampHeightfield.Radius;
            var pixels = stamp.Heightfield.GetPixelData<ushort>(0);
            for (int z = 0; z < size; z++)
            {
                int row = z * size;
                for (int x = 0; x < size; x++)
                {
                    if (pixels[row + x] != 0 && WaxStampHeightfield.TexelCenter(x, z).sqrMagnitude >= radiusSq)
                        throw new InvalidDataException($"307 柄が半径の外にあります: {id} ({x}, {z})");
                }
            }
        }

        private static HeightfieldProfile MeasureHeightfieldProfile(WaxStampHead stamp)
        {
            const int size = WaxStampHeightfield.Size;
            const int count = size * size;
            const int padded = size + 2;
            const float inf = 1e9f;
            const float maskThresholdMm = 0.05f;
            const float pitch = WaxStampHeightfield.Pitch;

            var pixels = stamp.Heightfield.GetPixelData<ushort>(0);
            var depthMm = new float[count];
            float maxDepthMm = 0f;
            for (int i = 0; i < count; i++)
            {
                float d = pixels[i] * WaxStampHeightfield.DepthUnit;
                depthMm[i] = d;
                if (d > maxDepthMm) maxDepthMm = d;
            }

            // 2-pass exact Euclidean distance transform (Felzenszwalb-Huttenlocher) with 0-distance sentinel border.
            var distSq = new float[count];
            var f = new float[padded];
            var d1 = new float[padded];
            var v = new int[padded];
            var zBreak = new float[padded + 1];

            // Pass 1: along Z (columns)
            for (int x = 0; x < size; x++)
            {
                f[0] = 0f;
                f[padded - 1] = 0f;
                for (int z = 0; z < size; z++)
                    f[z + 1] = depthMm[z * size + x] >= maskThresholdMm ? inf : 0f;
                DistanceTransform1D(f, d1, v, zBreak, padded);
                for (int z = 0; z < size; z++)
                    distSq[z * size + x] = d1[z + 1];
            }

            // Pass 2: along X (rows)
            var distMm = new float[count];
            float maxDistMm = 0f;
            for (int z = 0; z < size; z++)
            {
                int row = z * size;
                f[0] = 0f;
                f[padded - 1] = 0f;
                for (int x = 0; x < size; x++)
                    f[x + 1] = distSq[row + x];
                DistanceTransform1D(f, d1, v, zBreak, padded);
                for (int x = 0; x < size; x++)
                {
                    float dm = Mathf.Sqrt(d1[x + 1]) * pitch;
                    distMm[row + x] = dm;
                    if (dm > maxDistMm) maxDistMm = dm;
                }
            }

            double edgeSum = 0d;
            double shoulderSum = 0d;
            double centerSum = 0d;
            int edgeCount = 0;
            int shoulderCount = 0;
            int centerCount = 0;
            int interiorCount = 0;
            int flatInteriorCount = 0;
            int midDepthInteriorCount = 0;
            float centerMinDist = 0.70f * maxDistMm;
            float flatThreshold = 0.97f * maxDepthMm;

            for (int i = 0; i < count; i++)
            {
                float d = depthMm[i];
                if (d < maskThresholdMm) continue;
                float dm = distMm[i];
                if (dm >= 0.05f && dm <= 0.30f)
                {
                    edgeSum += d;
                    edgeCount++;
                }
                if (dm >= 0.45f && dm <= 0.85f)
                {
                    shoulderSum += d;
                    shoulderCount++;
                }
                if (dm >= centerMinDist)
                {
                    centerSum += d;
                    centerCount++;
                }
                if (dm >= 0.45f)
                {
                    interiorCount++;
                    if (d >= flatThreshold) flatInteriorCount++;
                    if (d >= 0.10f && d <= 0.45f) midDepthInteriorCount++;
                }
            }

            return new HeightfieldProfile(
                maxDepthMm,
                edgeCount > 0 ? (float)(edgeSum / edgeCount) : 0f,
                shoulderCount > 0 ? (float)(shoulderSum / shoulderCount) : 0f,
                centerCount > 0 ? (float)(centerSum / centerCount) : 0f,
                interiorCount > 0 ? (float)flatInteriorCount / interiorCount : 0f,
                edgeCount,
                shoulderCount,
                centerCount,
                midDepthInteriorCount);
        }

        private static void DistanceTransform1D(float[] f, float[] d, int[] v, float[] z, int n)
        {
            int k = 0;
            v[0] = 0;
            z[0] = float.NegativeInfinity;
            z[1] = float.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                float fq = f[q] + (float)q * q;
                float s;
                while (true)
                {
                    int vk = v[k];
                    s = (fq - (f[vk] + (float)vk * vk)) / (2f * (q - vk));
                    if (s <= z[k]) k--;
                    else break;
                }
                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = float.PositiveInfinity;
            }

            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q) k++;
                int vk = v[k];
                float diff = q - vk;
                d[q] = diff * diff + f[vk];
            }
        }
    }
}
#endif
