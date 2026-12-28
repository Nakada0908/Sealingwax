#if DEVELOPMENT_BUILD || UNITY_EDITOR
// デバッグ専用。TryCommit を経由せず、製品状態を直接編集して productSave で保存する。
namespace Sealingwax.Prototype
{
    public sealed partial class WaxFluidDemo
    {
        private const long InfiniteMoneyFloorYen = 999_999;
        private bool infiniteMoney;

        private void UpdateDebugCheats()
        {
            if (!infiniteMoney || productState == null || productSave == null
                || productState.MoneyYen >= InfiniteMoneyFloorYen) return;

            productState.MoneyYen = InfiniteMoneyFloorYen;
            productSave.Save(productState);
        }

        private void DrawDebugCheats()
        {
            if (productState == null || productSave == null) return;

            if (DrawButton("全開放＋所持金無限（ワンボタン）"))
            {
                infiniteMoney = true;
                productState.MoneyYen = InfiniteMoneyFloorYen;
                foreach (var colour in WaxShopCatalog.Colours)
                    productState.UnlockedColourIds.Add(colour.ColourId);
                foreach (var head in WaxHeadCatalog.All)
                    productState.OwnedHeadIds.Add(head.HeadId);
                foreach (var mould in WaxShopCatalog.AllMoulds)
                    productState.OwnedMouldIds.Add(mould.MouldId);
                foreach (var furnace in WaxFurnaceCatalog.All)
                    productState.OwnedFurnaceIds.Add(furnace.FurnaceId);
                productSave.Save(productState);
            }

            if (DrawButton(infiniteMoney ? "所持金無限：オン" : "所持金無限：オフ"))
                infiniteMoney = !infiniteMoney;

            if (DrawButton("所持金 +100,000"))
            {
                productState.MoneyYen += 100_000;
                productSave.Save(productState);
            }
            if (DrawButton("全色解放"))
            {
                foreach (var colour in WaxShopCatalog.Colours)
                    productState.UnlockedColourIds.Add(colour.ColourId);
                productSave.Save(productState);
            }
            if (DrawButton("全ヘッド所持"))
            {
                foreach (var head in WaxHeadCatalog.All)
                    productState.OwnedHeadIds.Add(head.HeadId);
                productSave.Save(productState);
            }
            if (DrawButton("全モールド所持"))
            {
                foreach (var mould in WaxShopCatalog.AllMoulds)
                    productState.OwnedMouldIds.Add(mould.MouldId);
                productSave.Save(productState);
            }
            if (DrawButton("全炉所持"))
            {
                foreach (var furnace in WaxFurnaceCatalog.All)
                    productState.OwnedFurnaceIds.Add(furnace.FurnaceId);
                productSave.Save(productState);
            }
            if (DrawButton("ラメ在庫 +10g"))
            {
                productState.GlitterStockGrams[WaxGlitterKind.Gold] = productState.GetGlitterStockGrams(WaxGlitterKind.Gold) + 10m;
                productState.GlitterStockGrams[WaxGlitterKind.Silver] = productState.GetGlitterStockGrams(WaxGlitterKind.Silver) + 10m;
                productState.GlitterStockGrams[WaxGlitterKind.Aurora] = productState.GetGlitterStockGrams(WaxGlitterKind.Aurora) + 10m;
                productSave.Save(productState);
            }
            if (DrawButton("時計 +1日"))
            {
                // 停止中は Advance が進めないため、停止状態を保ったまま時刻だけ進める。
                if (!WaxGameClock.Advance(productState, WaxGameClock.SecondsPerGameDay))
                    productState.GameTimeSeconds = checked(productState.GameTimeSeconds + WaxGameClock.SecondsPerGameDay);
                productSave.Save(productState);
            }
        }
    }
}
#endif
