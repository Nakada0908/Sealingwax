using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Sealingwax.Prototype
{
    // 項目380：売り場 ⇄ 工房のドア＋F遷移時の開始姿勢受け渡しと保存遷移ヘルパー。
    internal static class WaxRoomTransitions
    {
        private static bool enterWorkshopStanding;
        private static bool enterSalesFloorFromWorkshop;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetRuntimeState()
        {
            enterWorkshopStanding = false;
            enterSalesFloorFromWorkshop = false;
        }

        internal static void MarkEnterWorkshopStanding()
        {
            enterWorkshopStanding = true;
        }

        internal static bool ConsumeEnterWorkshopStanding()
        {
            bool value = enterWorkshopStanding;
            enterWorkshopStanding = false;
            return value;
        }

        internal static void MarkEnterSalesFloorFromWorkshop()
        {
            enterSalesFloorFromWorkshop = true;
        }

        internal static bool ConsumeEnterSalesFloorFromWorkshop()
        {
            bool value = enterSalesFloorFromWorkshop;
            enterSalesFloorFromWorkshop = false;
            return value;
        }

        internal static string ResolveDoorDestination(string currentSceneName) => currentSceneName switch
        {
            WaxRoomLayout.SalesFloorSceneName => WaxRoomLayout.WorkshopSceneName,
            WaxRoomLayout.WorkshopSceneName => WaxRoomLayout.SalesFloorSceneName,
            _ => null,
        };

        internal static bool TrySaveAndLoadScene(
            WaxProductSave save,
            WaxProductState state,
            string targetSceneName,
            Action<string> sceneLoader = null)
        {
            if (string.IsNullOrEmpty(targetSceneName)) return false;
            if (save != null && state != null)
                save.Save(state);

            if (sceneLoader != null)
                sceneLoader(targetSceneName);
            else
                SceneManager.LoadScene(targetSceneName);
            return true;
        }
    }
}
