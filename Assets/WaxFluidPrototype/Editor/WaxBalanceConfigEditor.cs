using UnityEditor;
using UnityEngine;

namespace Sealingwax.Prototype
{
    // WaxBalanceConfig の Inspector を日本語ラベルで表示するためのエディタ拡張。
    // 項目名（シリアライズ名）は変えないので、既存アセットの値はそのまま保持される。
    [CustomEditor(typeof(WaxBalanceConfig))]
    internal sealed class WaxBalanceConfigEditor : Editor
    {
        public override void OnInspectorGUI()
        {
            serializedObject.Update();

            Section("色の価格（円／袋・1袋50g）");
            Field("ColourPriceRed", "赤");
            Field("ColourPriceGold", "金");
            Field("ColourPriceWhite", "白");
            Field("ColourPriceBlue", "青");
            Field("ColourPriceGreen", "緑");
            Field("ColourPriceBlack", "黒");
            Field("ColourPricePink", "ピンク");
            Field("ColourPricePurple", "紫");
            Field("ColourPriceOrange", "オレンジ");
            Field("ColourPriceBrown", "茶");
            Field("ColourPriceYellow", "黄");
            Field("ColourPriceLightBlue", "水色");
            Field("ColourPriceYellowGreen", "黄緑");
            Field("ColourPriceMint", "ミント");
            Field("ColourPriceGray", "グレー");
            Field("ColourPriceCream", "クリーム");
            Field("ColourPriceNavy", "紺");

            Section("特注色");
            Field("CustomColourPricePerPieceYen", "特注色の価格（円／粒）");

            Section("モールドの価格（円）");
            Field("MouldPriceHeartYen", "ハート");
            Field("MouldPriceStarYen", "星");
            Field("MouldPriceSphereYen", "球体モールド価格");
            Field("MouldPriceSunflowerYen", "ヒマワリ");
            Field("MouldPriceDuckYen", "アヒル");
            Field("MouldPricePawYen", "肉球");

            Section("ヘッドの価格（円）");
            Field("HeadPriceSmallYen", "小サイズ");
            Field("HeadPriceLargeYen", "大サイズ");
            Field("PatternHeadPriceYen", "柄ヘッド（一律）");

            Section("炉の価格（円）");
            Field("FurnacePriceQuietKilnYen", "陶器炉");
            Field("FurnacePriceAstralYen", "星環の封蝋炉");

            Section("ラメ");
            Field("GlitterPacketPriceYen", "1パケットの価格（円）");
            Field("GlitterPacketGrams", "1パケットの量（g）");

            Section("お金まわり");
            Field("BuybackPriceYen", "簡易買取の価格（円／個）");
            Field("FreeRefillMoneyThresholdYen", "無料補充が効く所持金の上限（円）");
            Field("FreeRefillWorkPieces", "無料補充の作業単位（粒）");
            Field("StartingMoneyYen", "開始時の所持金（円）");

            Section("展示の評価");
            Field("EvaluationBaseProbabilityPercent", "購入確率の基本（％）");
            Field("EvaluationProbabilityPerMatch", "一致1件ごとの確率加算（％）");
            Field("EvaluationBasePriceYen", "価格の基本（円）");
            Field("EvaluationPricePerMatchYen", "一致1件ごとの価格加算（円）");

            Section("溶かし戻し");
            Field("ReuseRetentionRatio", "保持率（0.8＝80％戻る）");
            Field("ReuseStockCapGrams", "再利用在庫の上限（g）");

            Section("ショップのランダム枠");
            Field("RandomShopWaxSlotCount", "ワックスのランダム枠数");
            Field("RandomShopMinFactor", "価格係数の下限");
            Field("RandomShopMaxFactor", "価格係数の上限");

            Section("粒の表示サイズ（見た目のみ・物理不変）");
            Field("BeadVisualWidthMultiplier", "共通幅倍率（288基準 8.16mm に対する倍率）");
            Field("BeadVisualThicknessMultiplier", "共通厚み倍率（288基準 3.20mm に対する倍率）");
            Field("BeadShapeVisualScaleOctagon", "形別倍率：八角形");
            Field("BeadShapeVisualScaleSphere", "形別倍率：球体");
            Field("BeadShapeVisualScaleHeart", "形別倍率：ハート");
            Field("BeadShapeVisualScaleStar", "形別倍率：星");
            Field("BeadShapeVisualScaleSunflower", "形別倍率：ひまわり");
            Field("BeadShapeVisualScaleDuck", "形別倍率：アヒル");
            Field("BeadShapeVisualScalePaw", "形別倍率：肉球");

            Section("押印後の冷却（実プレイ専用）");
            Field("PostPressCoolingSpeedMultiplier", "押印後の冷却速度倍率（初期値 2.0 仮）");

            serializedObject.ApplyModifiedProperties();
        }

        private void Section(string title)
        {
            EditorGUILayout.Space();
            EditorGUILayout.LabelField(title, EditorStyles.boldLabel);
        }

        private void Field(string propertyName, string label)
        {
            var property = serializedObject.FindProperty(propertyName);
            if (property != null)
                EditorGUILayout.PropertyField(property, new GUIContent(label));
        }
    }
}
