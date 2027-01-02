#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEditor;
using UnityEngine;
using static Sealingwax.Prototype.WaxCheckHelpers;

namespace Sealingwax.Prototype
{
    // 項目159：残っている数値検証を1回のメニュー操作で順番に実行し、最後に [まとめ検証] を1ブロックで出力する。
    // 将来のチェックを追加する際は Steps 配列へ1行追加するだけで拡張できる。
    public static class WaxConsolidatedChecks
    {
        private const string Menu = "シーリングワックス/検証/まとめ検証（残り）";
        private const string Tag = "まとめ検証";
        private const string ProgressTitle = "まとめ検証（残り）";

        // WaxDensityFieldRenderer が共有する PlayerPrefs キー（編集・復元用）
        private static readonly string[] SharedPrefKeys =
        {
            "WaxOutlineSmoothingStrength",
            "WaxRimHeightSmoothingStrength",
            "WaxFormedEdgeSmoothingStrength",
        };

        private readonly struct CheckStep
        {
            public readonly string Id;
            public readonly string Name;
            public readonly Func<Action<string>, Func<string, float, bool>, IEnumerable<object>> CreateRoutine;

            public CheckStep(
                string id,
                string name,
                Func<Action<string>, Func<string, float, bool>, IEnumerable<object>> createRoutine)
            {
                Id = id;
                Name = name;
                CreateRoutine = createRoutine;
            }
        }

        private enum CheckOutcomeKind
        {
            Completed,
            Failed,
            Cancelled,
        }

        private readonly struct CheckOutcome
        {
            public readonly CheckStep Step;
            public readonly CheckOutcomeKind Kind;
            public readonly Exception Failure;
            public readonly string[] JudgmentLines;

            public CheckOutcome(
                CheckStep step,
                CheckOutcomeKind kind,
                Exception failure,
                string[] judgmentLines)
            {
                Step = step;
                Kind = kind;
                Failure = failure;
                JudgmentLines = judgmentLines ?? Array.Empty<string>();
            }
        }

        private sealed class DemoStateSnapshot
        {
            private readonly RenderTexture activeRenderTexture;
            private readonly (string key, bool hasKey, float value)[] prefs;
            private readonly (WaxFluidDemo demo, string json)[] demos;

            private DemoStateSnapshot(
                RenderTexture activeRenderTexture,
                (string key, bool hasKey, float value)[] prefs,
                (WaxFluidDemo demo, string json)[] demos)
            {
                this.activeRenderTexture = activeRenderTexture;
                this.prefs = prefs;
                this.demos = demos;
            }

            public static DemoStateSnapshot Capture()
            {
                var prefEntries = new (string key, bool hasKey, float value)[SharedPrefKeys.Length];
                for (int i = 0; i < SharedPrefKeys.Length; i++)
                {
                    string key = SharedPrefKeys[i];
                    bool hasKey = PlayerPrefs.HasKey(key);
                    float value = hasKey ? PlayerPrefs.GetFloat(key) : 0f;
                    prefEntries[i] = (key, hasKey, value);
                }

                WaxFluidDemo[] found = UnityEngine.Object.FindObjectsByType<WaxFluidDemo>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                var demoEntries = new (WaxFluidDemo demo, string json)[found.Length];
                for (int i = 0; i < found.Length; i++)
                {
                    demoEntries[i] = (found[i], EditorJsonUtility.ToJson(found[i]));
                }

                return new DemoStateSnapshot(RenderTexture.active, prefEntries, demoEntries);
            }

            public void Restore()
            {
                RenderTexture.active = activeRenderTexture != null ? activeRenderTexture : null;

                bool prefChanged = false;
                for (int i = 0; i < prefs.Length; i++)
                {
                    var entry = prefs[i];
                    bool currentHasKey = PlayerPrefs.HasKey(entry.key);
                    if (entry.hasKey)
                    {
                        if (!currentHasKey || !Mathf.Approximately(PlayerPrefs.GetFloat(entry.key), entry.value))
                        {
                            PlayerPrefs.SetFloat(entry.key, entry.value);
                            prefChanged = true;
                        }
                    }
                    else if (currentHasKey)
                    {
                        PlayerPrefs.DeleteKey(entry.key);
                        prefChanged = true;
                    }
                }
                if (prefChanged) PlayerPrefs.Save();

                for (int i = 0; i < demos.Length; i++)
                {
                    var entry = demos[i];
                    if (entry.demo == null) continue;
                    if (EditorJsonUtility.ToJson(entry.demo) != entry.json)
                    {
                        EditorJsonUtility.FromJsonOverwrite(entry.json, entry.demo);
                    }
                }
            }
        }

        private static readonly CheckStep[] Steps =
        {
            new CheckStep("147", "147 スプーンこぼれ", WaxSpoonSpillChecks.RunCore),
            new CheckStep("157", "157 段差の初出段階", WaxRimStepOriginChecks.RunCore),
            new CheckStep("184/193-3", "184・193-3 空中静止粒子と65辺境界", WaxFloatingParticlesChecks.RunCore),
            new CheckStep("187A-1", "187A 在庫の色表示キャッシュ", WaxFluidDemo.RunInventoryColorCacheChecks),
            new CheckStep("187A-2", "187A CPUマーブルの同値性", WaxSpoonFilmChecks.RunMarbleEquivalenceCore),
            new CheckStep("189", "189 ステーション移動", WaxSpoonStationChecks.RunCore),
            new CheckStep("191a/193", "191a・193 在庫と状態遷移", WaxFluidDemo.RunInventoryTransitionChecks),
            new CheckStep("191b-6", "191b 炉上のこぼれ廃棄", WaxSpoonStationChecks.RunOutsideTraySpillCore),
            new CheckStep("191b-7", "191b 放出中の攪拌密度フェード", WaxStirrerSpeedCapChecks.RunEmissionDensityFadeCore),
            new CheckStep("192", "192 シートの全色保持", WaxSpoonFilmChecks.RunAllColorsCore),
            new CheckStep("203", "203 完成品ペンの溝吸着・ふち塗り・陸と円盤外の無着色・描画合成・完成台ゲート", WaxPenChecks.RunCore),
            new CheckStep("197", "197 近傍探索グリッド範囲", WaxSpoonStationChecks.RunGridRangeCore),
            new CheckStep("199-1", "199 グルーの攪拌による濁り", WaxGlueCloudinessChecks.CheckStirring),
            new CheckStep("199-2", "199 グルーの濁りの保持", WaxGlueCloudinessChecks.CheckPersistence),
            new CheckStep("199-3", "199 グルー以外・異種混色時の濁り", WaxGlueCloudinessChecks.CheckOtherKinds),
            new CheckStep("202-1", "202 50℃以下の有限時間冷却", WaxThermalChecks.CheckCoolingTail),
            new CheckStep("202-2", "202 50℃より上の冷却曲線", WaxThermalChecks.CheckAboveCoolingTail),
            new CheckStep("213", "213 注いだ蝋の平均40℃での離型と上昇後の状態保持", WaxHeadReleaseChecks.CheckTemperatureRelease),
            new CheckStep("232", "232 製品レイヤー基盤", WaxProductFoundationChecks.RunCore),
            new CheckStep("233", "233 完成品の確定と保持", WaxFluidDemo.RunFinishedPieceChecks),
            new CheckStep("233a", "233a 工房の材料予約・投入・復帰", WaxWorkshopAdapterChecks.RunCore),
            new CheckStep("234a", "234a ワックスの無料補充", WaxFreeRefillChecks.RunCore),
            new CheckStep("234b", "234b 完成品の簡易買取", WaxBuybackChecks.RunCore),
            new CheckStep("235a", "235a 通常依頼の納品と機能解放", WaxRequestChecks.RunCore),
            new CheckStep("235b", "235b チュートリアルと8色初回付与", WaxTutorialChecks.RunCore),
            new CheckStep("236a", "236a 完成品の展示・取り下げ", WaxFluidDemo.RunDisplayChecks),
            new CheckStep("236b", "236b 客の好みとの合致・購入確率・価格", WaxCustomerEvaluationChecks.RunCore),
            new CheckStep("236c", "236c 来店・購入抽選・売却", WaxCustomerVisitChecks.RunCore),
            new CheckStep("237a", "237a 共通SKUと色の購入", WaxShopPurchaseChecks.RunCore),
            new CheckStep("237b", "237b 商品拡張・特注色・種類買い・モールド購入", WaxShopExtendedChecks.RunCore),
            new CheckStep("238a", "238a 在庫ロットの調合", WaxBlendingChecks.RunCore),
            new CheckStep("238b", "238b 目標色からの調合逆算", WaxBlendGuideChecks.RunCore),
            new CheckStep("238c", "238c 調合ガイドの実行", WaxBlendExecutionChecks.RunCore),
            new CheckStep("238d", "238d 色レシピの管理", WaxRecipeBookChecks.RunCore),
            new CheckStep("239b1", "239b1 種類別の物性定数表", WaxThermalChecks.CheckKindTable),
            new CheckStep("239b2", "239b2 混合ロットの投入と種類別融解", WaxBeadMeltingChecks.CheckMixedBatch),
            new CheckStep("239b3", "239b3 種類別の相判定と液体割合", WaxThermalChecks.CheckKindAggregation),
            new CheckStep("239b4", "239b4 異種混合の融解・攪拌・注ぎ・押印・固化", WaxMixedBatchChecks.RunCore),
            new CheckStep("239b5", "239b5 異種混合の製品契約（部分注湯・残渣/シート・完成品・復帰）", WaxFluidDemo.RunMixedProductContractChecks),
            new CheckStep("240", "240 ヘッドの購入と装備", WaxHeadPurchaseChecks.RunCore),
            new CheckStep("241a", "241a 柄データの変換とカタログ", WaxHeadPatternDataChecks.RunCore),
            new CheckStep("241b", "241b 量産柄ヘッドのカタログと購入・装備", WaxHeadPatternCatalogChecks.RunCore),
            new CheckStep("241c", "241c ヘッド一覧の並び順とプレビュー", WaxHeadListChecks.RunCore),
            new CheckStep("242", "242 ショップのランダム枠", WaxRandomShopChecks.RunCore),
            new CheckStep("243", "243 在庫ロットの並べ替えと色検索", WaxInventoryQueryChecks.RunCore),
            new CheckStep("244", "244 完成品の外観スナップショット", WaxFluidDemo.RunAppearanceSnapshotChecks),
            new CheckStep("245", "245 完成品の再利用（溶かし戻し）", WaxPieceReuseChecks.RunCore),
            new CheckStep("246a", "246a ラメ添加物の購入・在庫・ロット適用", WaxGlitterSupplyChecks.RunCore),
            new CheckStep("246b", "246b 炉の購入と装備", WaxFurnacePurchaseChecks.RunCore),
            new CheckStep("246c", "246c 炉モデルカタログ", WaxFurnaceModelCatalogChecks.RunCore),
            new CheckStep("247a", "247a 共通時計と画面遷移", WaxClockScreenChecks.RunCore),
            new CheckStep("247b", "247b プレイヤー移動と画面導線", WaxPlayerMovementChecks.RunCore),
            new CheckStep("248", "248 製品縦切りの統合・回帰ゲート", WaxProductIntegrationChecks.RunCore),
            new CheckStep("251", "251 金額・経済バランス設定", WaxBalanceChecks.RunCore),
            new CheckStep("253", "253 製品セーブの再試行とバックアップ復旧", WaxProductFoundationChecks.RunSaveRetryCore),
            new CheckStep("269", "269 モールド鋳造と在庫への反映", WaxMouldCastingChecks.RunCore),
            new CheckStep("270", "270 工房でのモールド鋳造", WaxFluidDemo.RunMouldWorkshopChecks),
            new CheckStep("271", "271 型の空洞と物理的な流し込み鋳造", WaxFluidDemo.RunMouldStageAChecks),
            new CheckStep("273", "273 ビーズの形メッシュとロットからの仕込み", WaxBeadMeltingChecks.CheckBeadShapes),
            new CheckStep("274", "274 モールドとビーズ輪郭の整合", WaxBeadMeltingChecks.CheckBeadOutlines),
            new CheckStep("275", "275 皿からの混ぜ入れと在庫消費", WaxWorkshopAdapterChecks.CheckTray),
            new CheckStep("276", "276 リセット時の皿の未融解ビーズ返却", WaxWorkshopAdapterChecks.CheckTrayReset),
            new CheckStep("277", "277 全炉のモデル読み込みと装備切り替え", WaxFurnaceModelCatalogChecks.RunAllFurnaces),
            new CheckStep("278", "278 蜂・ペガサス・バラ窓の柄読み込みと装備切り替え", WaxHeadPatternCatalogChecks.RunModelHeads),
            new CheckStep("279", "279 スプーン・へらのモデル読み込みと装備の保存・復元", WaxSpoonModelCatalogChecks.RunCore),
            new CheckStep("280", "280 ハンドル・モデルヘッドのGLB読み込みと装備の保存・復元", WaxHandleModelCatalogChecks.RunCore),
            new CheckStep("281", "281 マット3点のGLB読み込みと選択の保存・復元・フォールバック", WaxMatModelCatalogChecks.RunCore),
            new CheckStep("282", "282 ヘッド輪郭に沿う成形と無地形状ヘッド3点", WaxOutlineFormingChecks.RunCore),
            new CheckStep("283", "283 ペン着色マスクのヘッド輪郭追随", WaxPenOutlineChecks.RunCore),
            new CheckStep("284", "284 電気炉3点（005・011・017）の登録・装備・支持高", WaxFurnaceModelCatalogChecks.RunElectricFurnaces),
            new CheckStep("287", "287 輪郭適用範囲の修正（柄ヘッドは円・無地形状ヘッドは形に沿う）", WaxOutlineFormingChecks.RunOutlineScope),
            new CheckStep("288", "288 ビーズ見た目の大きさ調整（全形状の厚み約1/3と幅目安）", WaxBeadMeltingChecks.CheckBeadVisualSize),
            new CheckStep("291", "291 炉モデルのスケール（1000）・当初3炉のGLB高さと支持高・仮炉フォールバック", WaxFurnaceModelCatalogChecks.RunFurnaceScale),
            new CheckStep("294", "294 ショップの日替わりランダム品揃え（可変枠数・未所持優先）", WaxDailyRandomLineupChecks.RunCore),
            new CheckStep("295", "295 炉モデルの表示倍率（0.75）・実効スケール（750）・支持高スケール", WaxFurnaceModelCatalogChecks.RunDisplayScale),
            new CheckStep("296", "296 作業の流れ（6ステップ）ステートマシン", WaxWorkFlowChecks.RunCore),
            new CheckStep("299", "299 実プレイモード切替・対象対応表・ステップ連動ヒント", WaxFirstPersonPlayChecks.RunCore),
            new CheckStep("297", "297 調合モードの分離・一連の調合・作業入口の無効化", WaxBlendingScreenChecks.RunCore),
            new CheckStep("300", "300 プレーンな部屋・実寸の机・ゾーン非表示・一人称床基準", WaxEnvironmentSetChecks.RunCore),
            new CheckStep("289", "289 ヘッド一覧の日本語名・検索・並び替え・絞り込み・形アイコン", WaxHeadListImprovementChecks.RunCore),
            new CheckStep("302", "302 座り視点カメラ・パン範囲とマット左右端・机寸法と既定モード", WaxSeatedCameraChecks.RunCore),
            new CheckStep("307", "307 塗りつぶし柄の半数ドーム化とフラット維持", WaxHeadPatternCatalogChecks.RunDomeHalfSplit),
            new CheckStep("290", "290 全柄ヘッドの無地ヘッド統一・無地形状3点維持・サイズ拡縮・フォールバック", WaxHeadModelCatalogChecks.RunCore),
            new CheckStep("306", "306 色相環ピッカー（HSV⇔RGB往復・調合目標色・在庫ロット色検索）", WaxHueRingPickerChecks.RunCore),
            new CheckStep("310", "310 レイアウトマーカー（不在フォールバック・XZ比例スケールと底面接地・機能位置追従）", WaxLayoutMarkerChecks.RunCore),
            new CheckStep("312", "312 本番アトリエシーン（ブートストラップ・机リファレンス上面とPlay時非表示）", WaxAtelierSceneChecks.RunCore),
            new CheckStep("313", "313 座り視点の見回し無効化・姿勢固定（入力不変・工程カメラ維持・歩行維持）", WaxSeatedCameraChecks.RunHemisphereLook),
            new CheckStep("311", "311 塗りの分離（完成品所有・ローカル座標・完成台位置非依存・保存・展示保持）", WaxPaintSeparationChecks.RunCore),
            new CheckStep("315", "315 デフォルト実プレイ化（BuildSettings先頭Atelier・試作シーンWaxFluidTrial存続）", WaxAtelierSceneChecks.RunDefaultRealPlayCore),
            new CheckStep("317", "317 視点マーカー（既定位置・追従・不在フォールバック・冪等生成・ドメイン非影響）", WaxLayoutMarkerChecks.RunViewpointMarkerCore),
            new CheckStep("318", "318 起動時実プレイ初期化（FirstPersonPlay・座り視点カメラ・ゾーン非表示・切替一致）", WaxFluidDemo.RunBootRealPlayChecks),
            new CheckStep("319", "319 モデルカタログの読み込み・番号・シリーズ検索・カテゴリ別件数", WaxModelCatalogChecks.RunCore),
            new CheckStep("320", "320 図鑑の検索・カテゴリ絞り込み・詳細選択・全サムネイル", WaxModelEncyclopediaChecks.RunCore),
            new CheckStep("321", "321 ショップの配置・GLB陳列プール・日替わり品出し", WaxShopSceneChecks.RunCore),
            new CheckStep("322", "322 カート・会計・鍛冶依頼・所持の保存と翌日の品出し", WaxShopFlowChecks.RunCore),
            new CheckStep("337", "337 アトリエ作業ステップ連動カメラ（ストップ計算・イージング補間・対応表・ホーム一致）", WaxStepCameraChecks.RunCore),
            new CheckStep("339", "339 ショップ検査ビュー（対象解決・静止カメラ＆半透明黒オーバーレイ・無制限回転・複製破棄・カート追加・Inspector設定）", WaxShopInspectionChecks.RunCore),
            new CheckStep("341", "341 密度レイマーチの透視投影対応（描画選択・レイ構築・境界ボックス交差）", WaxRaymarchPerspectiveChecks.RunCore),
            new CheckStep("342", "342 操作ガイド（アトリエ次アクション対応表・外すボタン名・ショップレティクル/常駐/カウンターヒント）", WaxOperationGuideChecks.RunCore),
            new CheckStep("344", "344 図鑑3Dプレビュー（その場オーバーレイ・モデル配置・無制限回転・カメラ不変・読み込み失敗案内）", WaxEncyclopediaPreviewChecks.RunCore),
            new CheckStep("338", "338 炉一覧と図鑑のアイコン化（グリッド項目数・サムネイル解決と名前セルフォールバック・絞り込み一致）", WaxIconGridChecks.RunCore),
            new CheckStep("349", "349 形つき粒の拡充（全7形の型鋳造・肉球見た目・形混ぜ溶かし・保存復元）", WaxBeadShapeExpansionChecks.RunCore),
            new CheckStep("351", "351 円形押印フレーム（不足・適量・越流・無枠回帰）", WaxPressFrameChecks.RunCore),
            new CheckStep("353", "353 ショップの買い取り・ワックス注文・右カウンター近接", WaxShopFunctionsChecks.RunCore),
            new CheckStep("366", "366 実プレイUI土台（F12製作用UI切替・Canvas生成・工程連動パネル・お試しモード維持）", WaxFluidDemo.RunPlayUiFoundationChecks),
            new CheckStep("370", "370 アトリエ起動直後の開始工程LoadBeads保証（新規開始・ショップ復帰・Canvas初期パネル・試作シーン維持）", WaxFluidDemo.RunAtelierBootWorkStepChecks),
            new CheckStep("367", "367 ワックス投入UI（スプーン拡大表示・お着替え風選択パネル・1回押し1粒・上限制御）", WaxFluidDemo.RunSpoonLoadingUiChecks),
            new CheckStep("368", "368 実プレイUI（溶かす・注ぐ・押す・冷やす・外すの状態表示と操作）", WaxFluidDemo.RunStepPanelChecks),
            new CheckStep("371", "371 加熱の自動化（実プレイ加熱ボタン廃止・溶かす工程×炉上で自動ON・工程離脱でOFF・お試し維持）", WaxFluidDemo.RunAutoHeatingChecks),
            new CheckStep("372", "372 実プレイ（座り視点）注ぐ工程のE/Q/Z傾けとインタラクト競合優先・お試し維持", WaxFluidDemo.RunSeatedPourInputChecks),
            new CheckStep("373", "373 実プレイの初期付与と投入パネルの無料補充", WaxFluidDemo.RunNewGameRefillChecks),
            new CheckStep("374", "374 投入表示の粒と不透明背景・炉上の攪拌道具とスプーン外底の干渉", WaxFluidDemo.RunSpoonPlacementChecks),
            new CheckStep("376", "376 アトリエ実プレイのカーソル常時表示・非ロック維持と歩行ドラッグ視点", WaxFluidDemo.RunCursorVisibilityChecks),
            new CheckStep("377", "377 炉へ移動の一動作着座（炉到着・374座り位置・371自動加熱条件・お試し維持）", WaxFluidDemo.RunMoveToFurnaceOneActionChecks),
            new CheckStep("375", "375 加熱中近接視点でのドラッグ攪拌（383読み替え：許可条件・ドラッグ接続・非ドラッグ無攪拌・ヘラの出し入れ・炉離脱/Pour解除・お試し維持）", WaxFluidDemo.RunMeltDragStirChecks),
            new CheckStep("379", "379 型プレート7種の対応・形選択と鋳造セッションの表示連動", WaxFluidDemo.RunMouldPlateChecks),
            new CheckStep("381", "381 粒マスター7種の対応・スプーン拡大表示・ロット色・読み込み失敗時の生成メッシュ", WaxFluidDemo.RunBeadModelChecks),
            new CheckStep("382", "382 実プレイの溶かす工程保持・全溶融前後の［注ぐへ進む］・試作モードの自動遷移", WaxFluidDemo.RunMeltStepHoldChecks),
            new CheckStep("383", "383 加熱中近接カメラ視点（371一致・炉離脱復帰・拡大表示廃止・近接ドラッグ接続・382両立・試作カメラ不変）", WaxFluidDemo.RunHeatingCameraChecks),
            new CheckStep("384", "384 ワックス選択後のドラッグ配置・入れ方の調整（指定位置投入・置き直し在庫不変・範囲外/上限拒否・従来クリック不変）", WaxFluidDemo.RunSpoonDragPlaceChecks),
            new CheckStep("385", "385 道具・装飾タブの共通表示と完成品確定・トレイ配置・色塗り", WaxFluidDemo.RunTabItemsRestoreChecks),
            new CheckStep("365", "365 平台のランダム袋の形ランダム（7形GLB・WaxFill色一致・形つき50gロット購入）", WaxPlatformShapeBagChecks.RunCore),
            new CheckStep("378", "378 家具モデル（陳列段526・カウンター527）のショップ組み込み・棚面接地・カテゴリ純度・フォールバック", WaxShopFurnitureChecks.RunCore),
            new CheckStep("380", "380 部屋の組み立てとシーン再構成（売り場陳列・499/528〜534・ドアF遷移・自動立ち上がり・工房表記）", WaxRoomsScenesChecks.RunCore),
            new CheckStep("386", "386 八角形デフォルト統一・粒表示サイズ拡大（WaxBalanceConfig一元化・全スプーン収まり・物理不変）", WaxFluidDemo.RunOctagonDefaultAndBeadSizeChecks),
            new CheckStep("387", "387 ショップ陳列の統一（全正面・ハンドルはヘッドなし・平台は四角机に9袋・ワックス棚18枠埋め）", WaxShopDisplayUnifyChecks.RunCore),
            new CheckStep("388", "388 投入パネルのロットカードで粒3Dモデル＋ロット色表示・形一致・キャッシュ・フォールバック", WaxFluidDemo.RunLoadingPanelBeadModelChecks),
            new CheckStep("390", "390 炉への即時移行・加熱中近接カメラ・粒マスターの斜面接地", WaxFluidDemo.RunFurnaceSnapAndBeadSeatingChecks),
            new CheckStep("389", "389 調合の分かりやすさ（予測色一致・状態表示と案内の追随・確定前結果と生成ロットの一致）", WaxBlendingClarityChecks.RunCore),
            new CheckStep("391", "391 溶かす画面のヘラの出し入れ・挿入中だけのドラッグ攪拌・自動攪拌廃止", WaxFluidDemo.RunSpatulaStirChecks),
            new CheckStep("392", "392 実プレイ（座り視点）注ぐ工程のWASD/矢印スプーン位置移動・範囲クランプ・傾け同時移動・他工程非対象", WaxFluidDemo.RunSeatedPourMoveChecks),
            new CheckStep("393", "393 本番（実プレイ）の押し深さ1.1mm・押す速さ22mm/s固定と切替廃止・試作モード変更維持", WaxFluidDemo.RunPressFixedChecks),
            new CheckStep("395", "395 実プレイの押印後冷却加速（冷やす工程のみ倍率適用・外す条件不変・試作モード非適用）", WaxFluidDemo.RunPostPressCoolingChecks),
        };

        private static IEnumerator<object> activeRun;

        internal static bool IsRunning => activeRun != null;

        [MenuItem(Menu, true)]
        private static bool CanRun() =>
            activeRun == null
            && !WaxSpoonSpillChecks.IsRunning
            && !WaxRimStepOriginChecks.IsRunning
            && !WaxRimConditionChecks.IsRunning
            && !WaxRimSweepChecks.IsRunning
            && !WaxFloatingParticlesChecks.IsRunning
            && !EditorApplication.isPlayingOrWillChangePlaymode;

        [MenuItem(Menu)]
        public static void Run()
        {
            if (!CanRun()) return;
            Require(!EditorApplication.isPlayingOrWillChangePlaymode,
                $"[{Tag}] Play 停止中に実行してください。");

            Debug.Log($"[{Tag}] 開始: 計{Steps.Length.ToString(CultureInfo.InvariantCulture)}チェックを順次実行します（Tick駆動）");

            activeRun = RunRoutine().GetEnumerator();
            EditorApplication.update += Tick;
            AssemblyReloadEvents.beforeAssemblyReload += Stop;
            EditorApplication.playModeStateChanged += OnPlayModeChanged;
        }

        private static void Tick()
        {
            try
            {
                if (activeRun == null || !activeRun.MoveNext()) Stop();
            }
            catch (Exception error)
            {
                Stop();
                Debug.LogException(error);
            }
        }

        private static void OnPlayModeChanged(PlayModeStateChange state)
        {
            if (state == PlayModeStateChange.ExitingEditMode)
            {
                Debug.Log($"[{Tag}] PlayMode 切替のためまとめ検証を安全に中断しました。");
                Stop();
            }
        }

        private static void Stop()
        {
            EditorApplication.update -= Tick;
            AssemblyReloadEvents.beforeAssemblyReload -= Stop;
            EditorApplication.playModeStateChanged -= OnPlayModeChanged;
            var current = activeRun;
            activeRun = null;
            try
            {
                current?.Dispose();
            }
            finally
            {
                if (!Application.isBatchMode) EditorUtility.ClearProgressBar();
            }
        }

        private static bool UpdateCleanupProgress(int index, string stepName, string detail)
        {
            if (Application.isBatchMode) return false;
            float overall = Mathf.Clamp01((index + 1f) / Steps.Length);
            return EditorUtility.DisplayCancelableProgressBar(
                ProgressTitle,
                $"({index + 1}/{Steps.Length}) {stepName}: {detail}",
                overall);
        }

        private static IEnumerable<object> RunRoutine()
        {
            DemoStateSnapshot snapshot = DemoStateSnapshot.Capture();
            var outcomes = new List<CheckOutcome>(Steps.Length);
            bool abortedByCancel = false;

            try
            {
                for (int index = 0; index < Steps.Length; index++)
                {
                    CheckStep step = Steps[index];
                    snapshot.Restore();

                    IEnumerator<object> enumerator = null;
                    Exception failure = null;
                    var capturedLines = new List<string>();
                    bool stepCancelled = false;

                    void RecordLine(string line)
                    {
                        if (!string.IsNullOrWhiteSpace(line))
                            capturedLines.Add(line.TrimEnd('\r', '\n'));
                    }

                    bool ReportStepProgress(string info, float stepProgress)
                    {
                        float overall = (index + Mathf.Clamp01(stepProgress)) / Steps.Length;
                        string message = $"({index + 1}/{Steps.Length}) {step.Name}: {info}";
                        if (!Application.isBatchMode
                            && EditorUtility.DisplayCancelableProgressBar(ProgressTitle, message, overall))
                        {
                            stepCancelled = true;
                            return true;
                        }
                        return false;
                    }

                    try
                    {
                        try
                        {
                            enumerator = step.CreateRoutine(RecordLine, ReportStepProgress).GetEnumerator();
                        }
                        catch (Exception error)
                        {
                            failure = error;
                        }

                        while (failure == null && !stepCancelled)
                        {
                            bool hasNext;
                            try
                            {
                                hasNext = enumerator.MoveNext();
                            }
                            catch (Exception error)
                            {
                                failure = error;
                                break;
                            }

                            if (!hasNext) break;
                            yield return enumerator.Current;
                        }
                    }
                    finally
                    {
                        try
                        {
                            enumerator?.Dispose();
                        }
                        catch (Exception disposeError)
                        {
                            Debug.LogException(disposeError);
                            failure ??= disposeError;
                        }
                    }

                    if (stepCancelled)
                    {
                        snapshot.Restore();
                        outcomes.Add(new CheckOutcome(
                            step, CheckOutcomeKind.Cancelled, null, capturedLines.ToArray()));
                        abortedByCancel = true;
                        break;
                    }

                    if (failure != null)
                    {
                        Debug.LogError($"[{Tag}] {step.Name} が例外で失敗しました: {failure.GetType().Name}: {failure.Message}");
                        Debug.LogException(failure);
                        outcomes.Add(new CheckOutcome(
                            step, CheckOutcomeKind.Failed, failure, capturedLines.ToArray()));
                    }
                    else
                    {
                        outcomes.Add(new CheckOutcome(
                            step, CheckOutcomeKind.Completed, null, capturedLines.ToArray()));
                    }

                    snapshot.Restore();
                    if (UpdateCleanupProgress(index, step.Name, "状態復旧・メモリ解放中"))
                    {
                        abortedByCancel = true;
                        break;
                    }

                    EditorUtility.UnloadUnusedAssetsImmediate();
                    GC.Collect();
                    GC.WaitForPendingFinalizers();

                    // Unity Editor の遅延 GPU 解放・コマンドキュー消化のため2フレーム譲る
                    yield return null;
                    yield return null;
                }

                string summary = FormatConsolidatedSummary(outcomes, abortedByCancel, out bool hasFailure);
                if (hasFailure) Debug.LogError(summary);
                else Debug.Log(summary);
            }
            finally
            {
                snapshot.Restore();
            }
        }

        private static string FormatConsolidatedSummary(
            List<CheckOutcome> outcomes, bool cancelled, out bool hasFailure)
        {
            int completed = 0;
            int failed = 0;
            string cancelledName = null;

            for (int i = 0; i < outcomes.Count; i++)
            {
                switch (outcomes[i].Kind)
                {
                    case CheckOutcomeKind.Completed:
                        completed++;
                        break;
                    case CheckOutcomeKind.Failed:
                        failed++;
                        break;
                    case CheckOutcomeKind.Cancelled:
                        cancelledName = outcomes[i].Step.Name;
                        break;
                }
            }
            hasFailure = failed > 0;

            var sb = new StringBuilder(2048);
            if (cancelled)
            {
                string cancelledLabel = cancelledName ?? "処理中";
                sb.AppendLine($"[{Tag}] 中断（実行={outcomes.Count.ToString(CultureInfo.InvariantCulture)}/{Steps.Length.ToString(CultureInfo.InvariantCulture)}"
                    + $"、完了={completed.ToString(CultureInfo.InvariantCulture)}"
                    + $"、失敗={failed.ToString(CultureInfo.InvariantCulture)}"
                    + $"、中断={cancelledLabel}）");
            }
            else
            {
                sb.AppendLine($"[{Tag}] 全チェック完了（実行={outcomes.Count.ToString(CultureInfo.InvariantCulture)}/{Steps.Length.ToString(CultureInfo.InvariantCulture)}"
                    + $"、完了={completed.ToString(CultureInfo.InvariantCulture)}"
                    + $"、失敗={failed.ToString(CultureInfo.InvariantCulture)}）");
            }

            for (int i = 0; i < outcomes.Count; i++)
            {
                CheckOutcome outcome = outcomes[i];
                string kindLabel = outcome.Kind switch
                {
                    CheckOutcomeKind.Completed => "完了",
                    CheckOutcomeKind.Failed => "失敗",
                    CheckOutcomeKind.Cancelled => "中断",
                    _ => outcome.Kind.ToString(),
                };
                sb.AppendLine($"--- {outcome.Step.Name} [{kindLabel}] ---");

                if (outcome.JudgmentLines.Length > 0)
                {
                    for (int lineIndex = 0; lineIndex < outcome.JudgmentLines.Length; lineIndex++)
                        sb.AppendLine(outcome.JudgmentLines[lineIndex]);
                }
                else if (outcome.Kind == CheckOutcomeKind.Completed)
                {
                    sb.AppendLine("(判定行なし)");
                }

                if (outcome.Failure != null)
                {
                    sb.AppendLine($"失敗詳細: {outcome.Failure.GetType().Name}: {outcome.Failure.Message}");
                }
            }

            return sb.ToString();
        }
    }
}
#endif
