using HarmonyLib;
using RimWorld;
using Verse;
using static Collections.AddonsDragIndices;

namespace Collections;

internal static class AddonsDrag
{
    [HarmonyPatch(typeof(Page_ModsConfig), "onReorderedAction", typeof(int), typeof(int))]
    private static class ReorderEnabled
    {
        private static bool Prefix(Page_ModsConfig __instance, ref int from, ref int to)
        {
            var lists = AddonsPage.DragLists(__instance, active: true);
            from = NativeRow(lists, from);
            to = NativeSlot(lists, to);

            return from >= 0 && to >= 0;
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "onMultiReorderedAction", typeof(int), typeof(int), typeof(int), typeof(int))]
    private static class MoveBetweenLists
    {
        private static bool Prefix(Page_ModsConfig __instance, ref int from, int fromGroup, ref int to, int toGroup)
        {
            if (fromGroup == 0 && toGroup == 1)
            {
                from = NativeRow(AddonsPage.DragLists(__instance, active: false), from);
                to = NativeSlot(AddonsPage.DragLists(__instance, active: true), to);

                return from >= 0 && to >= 0;
            }

            if (fromGroup == 1 && toGroup == 0)
            {
                from = NativeRow(AddonsPage.DragLists(__instance, active: true), from);

                return from >= 0;
            }

            return true;
        }
    }
}
