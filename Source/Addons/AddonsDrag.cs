using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace Collections;

internal static class AddonsDrag
{
    private static int NativeRow((List<ModMetaData> Visible, List<ModMetaData> Native) lists, int row)
    {
        if (ReferenceEquals(lists.Visible, lists.Native))
            return row;

        return (uint)row < (uint)lists.Visible.Count ? lists.Native.IndexOf(lists.Visible[row]) : -1;
    }

    private static int NativeSlot((List<ModMetaData> Visible, List<ModMetaData> Native) lists, int slot)
    {
        if (ReferenceEquals(lists.Visible, lists.Native))
            return slot;

        if ((uint)slot > (uint)lists.Visible.Count)
            return -1;

        if (lists.Visible.Count == 0)
            return lists.Native.Count;

        var anchor = NativeRow(lists, slot == 0 ? 0 : slot - 1);

        return anchor < 0 || slot == 0 ? anchor : anchor + 1;
    }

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
