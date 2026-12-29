# ブリーフ 289：ヘッド一覧の改善（日本語名・検索・並び替え・形アイコン）

## 背景（ユーザー要望、2026-12-29 実機から）
ヘッド一覧の改善点：
1. 一覧の一部が英語名（スラッグ）のまま → **日本語の表示名** にする
2. **名前で検索** できるようにする
3. **名前順に並び替え** できるようにする
4. **未所持のヘッドも表示** する（所持状態が分かる形で）
5. アイコンが全部ただの赤い丸で、押す形と一致しない → **そのヘッドの形・柄そのままのアイコン** にする（ハートのヘッドならハートのアイコン）
6. **サイズ（大・中・小）** と **形** でも絞り込めるようにする（サイズは現状3種、今後増える前提でデータ駆動に）

## 作業1：pattern-051〜190 の日本語名（140件）
`WaxHeadPatternCatalog` の pattern-051〜190 は表示名が英語スラッグのまま。これら全件に日本語の表示名を付ける。

### 命名の流儀（既存 002〜050 が正本）
既存の名前の例：朝凪の山／夕波の白鳥／三つ輪結び／夜の蝶／ひらく貝殻／風の渦／午後の珈琲／水面の蓮／砂の時計／秘密の鍵／紙の小舟／森のきのこ／岬の灯台／森のきつね／ひらいた本／水晶の庭／実りのりんご／銀のさかな／秋のもみじ／野うさぎ／台所のやかん／こいぬの足あと／夕暮れのベル／小さな王冠／輪のある惑星／旅のブーツ／奏でるヴァイオリン／チェスのナイト／封じた便り／六花の紋／時計塔の歯車／蜂蜜の小部屋／扇の舞／ざくろの断面／摩天楼の夜明け

### 命名ルール
- 柄の内容が伝わる、短い日本語の名詞句（目安 3〜8 字）。「〜の〜」の形か、情景のある一語にする。
- 既存の名前（002〜050 と、モデルヘッド・無地ヘッド等の日本語名）と **重複させない**。140件同士でも重複させない。
- 英語スラッグの直訳に寄せすぎない（例：resonance→「共鳴」だけ、では味気ない。「残響の渦」のように情景を持たせる）。ただし柄と無関係な名前は付けない。
- 対象スラッグ一覧（この順で pattern-051〜190）：
  resonance, lyre, wheat, pine, meander, pulse, rugby, torii, fountain, owl, jellyfish, swing, dragonfly, dragon, chasen, helix, balloon, spectacles, clapper, accordion, anchor, iris, cobweb, onsen, thundercloud, nib, onigiri, spinning-top, headphones, treble-clef, elephant, candle, palette, icecream, basket, bicycle, basketball, strawberry, mortar, antlers, quatrefoil, sunburst, dovetail-cross, deco-steps, seigaiha, scissors, bulb, windmill, penguin, mortarboard, seven-vesicas, five-rings, triple-prisms, double-volute, arrow-fletching, abacus, crab, map-pin, gift-bow, magnifier, oblique-fluting, three-spindles, curved-louvers, checker-stone, pendant-gable, watering-can, ping-pong, typewriter, mitten, popcorn, filigree-heart, five-horseshoes, truchet-paths, folded-pleats, isometric-box, commuter-train, joystick, flask, thread-spool, octopus, bat, fluke, gallop, hedgehog, pineapple, lucky-dice, rotary-phone, stepladder, travel-case, wrapped-candy, bananas, chameleon, helicopter, squirrel, toucan, admission-ticket, chopsticks-rest, kick-scooter, laundry-line, rabbit-ear-tv, eucalyptus-koala, explorer-submarine, flamingo, howling-wolf, pear-pair, heart-card-fan, ramen-egg, ribbon-kite, stargazing-scope, trail-backpack, beaver, brontosaurus, narwhal, palm-island, red-bell-pepper, bubble-wand, drifting-dandelion, flag-mailbox, folded-crane, vinyl-tonearm, kangaroo, radish, sea-lion, seahorse, zebra, baguette-paper-sleeve, bee-flight-trail, canvas-deck-chair, domed-camp-lantern, paint-roller-tray, curling-stone, grapes, kiwi-bird, manta-ray, snow-leopard, birdhouse, finish_flag, gingham_jam, hydrant, inline_skate
- 名前の一覧表（ID と付けた名前の対応）は PR 本文にも載せる（検収用）。

## 作業2：一覧の検索・並び替え・絞り込み
対象はヘッド一覧 UI（既存のヘッド選択リスト）。絞り込み・並び替えのロジックは製品レイヤーのテスト可能な関数に切り出す。
- **名前検索**：テキスト入力で表示名の部分一致検索（日本語名で引けること）。
- **並び替え**：名前順（日本語の読み順＝文字列順でよい）を追加する。既存の並び（既定順）も選べるようにする。
- **未所持の表示**：未所持ヘッドも一覧に出し、所持／未所持が一目で分かる表示にする（未所持は選択＝購入導線の既存仕様に従う。無ければ「未所持」と分かるだけにし、購入処理は作らない）。
- **サイズ絞り込み**：大・中・小（既存のサイズ区分）で絞り込める。区分はデータ駆動（今後増えてもよい形）。
- **形絞り込み**：形（円／非円形の形状ヘッド等、既存の輪郭データの区分）で絞り込める。

## 作業3：形アイコン
- 一覧のアイコンを、現在の赤い丸の汎用アイコンから、**各ヘッドの輪郭・柄から生成した画像** に替える（例：ハートのヘッドならハート形のアイコンになる）。
- 生成は既存データ（輪郭 r(θ)、柄データ／高さ場）から行い、追加の画像アセットは作らない。生成結果は使い回せるようキャッシュする。
- 生成に失敗したヘッドは従来アイコンにフォールバックする。

## チェック
- まとめ検証に新規チェック **"289"** を追加する：
  - 全ヘッド定義の表示名が日本語名を持ち（英語スラッグのままのものが無い）、重複が無い
  - 名前検索・サイズ絞り込み・形絞り込み・名前順ソートの各関数が代表ケースで正しく動く
  - アイコン生成が全ヘッドで（フォールバック含め）有効な画像を返す
- 既存チェックの条件は変更しない。

## 制約（いつもの通り）
- 製品レイヤーの型・メンバは `internal`。新規バッファ・UAV 追加禁止。シミュレーション本体には触らない。
- 色空間（Linear）と IMGUI の方針は変更しない。
- 作業前後に `python3 -B Tools/check_viscosity_curve.py` を1回ずつ実行し、exit 0 を確認する。
- brief ファイル（brief-289.md）はコミットに含めない。PR を作成し、本文に変更点・プローブ結果・判断事項と、作業1の名前対応表を書く。
