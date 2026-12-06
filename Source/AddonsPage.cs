using System;
using System.Collections.Generic;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class AddonsPage(Page_ModsConfig page)
{
    private static readonly ConditionalWeakTable<Page_ModsConfig, AddonsPage> Views = new();
    private static readonly AccessTools.FieldRef<Page_ModsConfig, ModMetaData> Selected = Field<ModMetaData>("primarySelectedMod");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, List<ModMetaData>> SelectedMods = Field<List<ModMetaData>>("selectedMods");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, int> SelectionIndex = Field<int>("lastSelectedIndex");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, int> SelectionGroup = Field<int>("lastSelectedGroupId");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, int> ActiveGroup = Field<int>("activeGroupId");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, int> InactiveGroup = Field<int>("inactiveGroupId");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, Vector2> ActiveScroll = Field<Vector2>("activeModListScrollPosition");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, Vector2> InactiveScroll = Field<Vector2>("inactiveModListScrollPosition");
    private readonly AddonsListFilter activeFilter = new();
    private readonly AddonsListFilter inactiveFilter = new();
    private readonly List<ModMetaData> visibleActive = new();
    private readonly List<ModMetaData> visibleInactive = new();
    private List<ModMetaData> nativeActive;
    private List<ModMetaData> nativeInactive;
    private IReadOnlyList<WorkshopCollection> followed;
    private bool InactiveFiltered => inactiveFilter.Id != null;
    private bool projecting;
    private int nativeIndexBeforeDraw;
    private ModMetaData primaryBeforeDraw;
    private int projectedIndexBeforeDraw;
    private int groupBeforeDraw;
    private ModMetaData anchor;
    private ModMetaData previousPrimary;
    private int previousNativeIndex;
    private int previousGroup;

    private static AccessTools.FieldRef<Page_ModsConfig, T> Field<T>(string name) =>
        AccessTools.FieldRefAccess<Page_ModsConfig, T>(name);

    private static bool Projecting(Page_ModsConfig page) =>
        Views.TryGetValue(page, out var view) && view.projecting;

    private static void DrawFilter(Rect area, TaggedString caption, Page_ModsConfig page, bool active)
    {
        var view = Views.GetValue(page, static owner => new AddonsPage(owner));
        var filter = view.FilterFor(active);
        var label = $"{caption}: {filter.Label}".Truncate(area.width - 32);
        if (!Widgets.ButtonText(area, $"{label} ▾", active: !ReorderableWidget.Dragging))
            return;

        var options = new List<FloatMenuOption>(view.followed.Count + 2)
        {
            new("All", () => view.Choose(active, null)),
            new("Mine", () => view.Choose(active, 0))
        };
        foreach (var collection in view.followed)
            options.Add(new(collection.Title, () => view.Choose(active, collection.Id)));
        Find.WindowStack.Add(new FloatMenu(options));
    }

    private AddonsListFilter FilterFor(bool active) => active ? activeFilter : inactiveFilter;

    private void Choose(bool active, ulong? id)
    {
        var filter = FilterFor(active);
        if (filter.Id == id)
            return;
        filter.Update(id, followed);
        ResetScroll(active);
    }

    private void ResetScroll(bool active)
    {
        anchor = null;
        if (active)
            ActiveScroll(page) = default;
        else
            InactiveScroll(page) = default;
    }

    private void RefreshFilter(bool active)
    {
        var filter = FilterFor(active);
        var id = filter.Id;
        filter.Update(id, followed);
        if (filter.Id != id)
            ResetScroll(active);
    }

    private static (List<ModMetaData> Active, List<ModMetaData> Inactive) ProjectLists(
        (List<ModMetaData> Active, List<ModMetaData> Inactive) lists, Page_ModsConfig page)
    {
        var view = Views.GetValue(page, static owner => new AddonsPage(owner));
        var followed = CollectionsIntegration.Profile.All;
        if (!ReferenceEquals(view.followed, followed))
        {
            view.followed = followed;
            view.RefreshFilter(active: true);
            view.RefreshFilter(active: false);
        }
        view.nativeActive = lists.Active;
        view.nativeInactive = lists.Inactive;
        if (view.activeFilter.Id == null && !view.InactiveFiltered)
            return lists;

        Fill(view.activeFilter, view.visibleActive, lists.Active);
        Fill(view.inactiveFilter, view.visibleInactive, lists.Inactive);
        var selection = SelectedMods(page);
        for (var index = selection.Count - 1; index >= 0; index--)
        {
            var mod = selection[index];
            var filter = view.FilterFor(mod.Active);
            if (filter.Id != null && !filter.Includes((ulong)mod.GetPublishedFileId()))
                selection.RemoveAt(index);
        }
        view.ProjectSelection();
        view.projecting = true;
        return (view.VisibleList(active: true), view.VisibleList(active: false));
    }

    private static void Fill(AddonsListFilter filter, List<ModMetaData> visible, List<ModMetaData> source)
    {
        visible.Clear();
        if (filter.Id == null)
            return;
        foreach (var mod in source)
            if (filter.Includes((ulong)mod.GetPublishedFileId()))
                visible.Add(mod);
    }

    private void ProjectSelection()
    {
        nativeIndexBeforeDraw = SelectionIndex(page);
        groupBeforeDraw = SelectionGroup(page);
        primaryBeforeDraw = Selected(page);
        var active = primaryBeforeDraw?.Active == true;
        var sameSelection = primaryBeforeDraw == previousPrimary && nativeIndexBeforeDraw == previousNativeIndex && groupBeforeDraw == previousGroup;
        var currentAnchor = sameSelection && anchor?.Active == active ? anchor : primaryBeforeDraw;
        projectedIndexBeforeDraw = VisibleList(active).IndexOf(currentAnchor);
        SelectionIndex(page) = projectedIndexBeforeDraw;
    }

    private void RestoreSelection()
    {
        projecting = false;
        var primary = Selected(page);
        var active = primary?.Active == true;
        var visible = VisibleList(active);
        var index = SelectionIndex(page);
        anchor = (uint)index < (uint)visible.Count ? visible[index] : null;
        if (primary == primaryBeforeDraw && index == projectedIndexBeforeDraw && SelectionGroup(page) == groupBeforeDraw)
            SelectionIndex(page) = nativeIndexBeforeDraw;
        else
            SelectionIndex(page) = (active ? nativeActive : nativeInactive).IndexOf(anchor);
        previousPrimary = primary;
        previousNativeIndex = SelectionIndex(page);
        previousGroup = SelectionGroup(page);
    }

    private List<ModMetaData> VisibleList(bool active) => FilterFor(active).Id == null
        ? active ? nativeActive : nativeInactive
        : active ? visibleActive : visibleInactive;

    internal static (List<ModMetaData> Visible, List<ModMetaData> Native) DragLists(Page_ModsConfig page, bool active)
    {
        if (!Views.TryGetValue(page, out var view))
            return default;
        return (view.VisibleList(active), active ? view.nativeActive : view.nativeInactive);
    }

    private static List<ModMetaData> VisibleActive(List<ModMetaData> native, Page_ModsConfig page) =>
        Views.TryGetValue(page, out var view) && view.projecting ? view.VisibleList(active: true) : native;

    private static bool ShowDownloads(bool inactive, Page_ModsConfig page) =>
        inactive && (!Views.TryGetValue(page, out var view) || !view.InactiveFiltered);

    private static bool PrepareRowSelection(bool clicked, Page_ModsConfig page, ModMetaData mod, List<ModMetaData> list, int index)
    {
        if (clicked && Projecting(page))
        {
            var group = mod.Active ? ActiveGroup(page) : InactiveGroup(page);
            if (SelectionGroup(page) != group || (uint)SelectionIndex(page) >= (uint)list.Count)
            {
                SelectionIndex(page) = index;
                SelectionGroup(page) = group;
            }
        }
        return clicked;
    }

    private static CodeInstruction Call(string method) =>
        new(OpCodes.Call, AccessTools.DeclaredMethod(typeof(AddonsPage), method));

    [HarmonyPatch(typeof(Page_ModsConfig), nameof(Page_ModsConfig.DoWindowContents), typeof(Rect))]
    private static class DrawPage
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var lists = AccessTools.DeclaredMethod(typeof(Page_ModsConfig), "ModListsInOrder", Type.EmptyTypes);
            var active = AccessTools.DeclaredField(typeof(Page_ModsConfig), "filteredActiveModListOrderCached");
            var label = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.Label), [typeof(Rect), typeof(TaggedString)]);
            var listReads = 0;
            var activeReads = 0;
            var headers = 0;
            string captionKey = null;
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldstr)
                    captionKey = instruction.operand as string;
                if (instruction.Calls(label) && captionKey is "Disabled" or "Enabled")
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                    yield return new CodeInstruction(captionKey == "Enabled" ? OpCodes.Ldc_I4_1 : OpCodes.Ldc_I4_0);
                    yield return Call(nameof(DrawFilter));
                    captionKey = null;
                    headers++;
                    continue;
                }
                yield return instruction;
                if (instruction.Calls(lists))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return Call(nameof(ProjectLists));
                    listReads++;
                }
                else if (instruction.LoadsField(active))
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return Call(nameof(VisibleActive));
                    activeReads++;
                }
            }
            if (listReads != 1 || activeReads != 1 || headers != 2)
                throw new InvalidOperationException("The native Mods list and header anchors could not be located.");
        }

        private static void Postfix(Page_ModsConfig __instance)
        {
            if (Views.TryGetValue(__instance, out var view) && view.projecting)
                view.RestoreSelection();
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "DoModList", new[] { typeof(Rect), typeof(List<ModMetaData>), typeof(Vector2), typeof(int), typeof(Action<int, int>) },
        new[] { ArgumentType.Normal, ArgumentType.Normal, ArgumentType.Ref, ArgumentType.Ref, ArgumentType.Normal })]
    private static class DrawList
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var inactiveGroup = AccessTools.DeclaredField(typeof(Page_ModsConfig), "inactiveGroupId");
            var readInactiveGroup = false;
            var downloads = 0;
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (readInactiveGroup && instruction.opcode == OpCodes.Ceq)
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return Call(nameof(ShowDownloads));
                    downloads++;
                }
                readInactiveGroup = instruction.LoadsField(inactiveGroup);
            }
            if (downloads != 1)
                throw new InvalidOperationException("The native Mods download anchor could not be located.");
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "DoModRow", typeof(Rect), typeof(ModMetaData), typeof(List<ModMetaData>), typeof(int), typeof(bool))]
    private static class SelectRow
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var button = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.ButtonInvisible), [typeof(Rect), typeof(bool)]);
            var buttons = 0;
            foreach (var instruction in instructions)
            {
                yield return instruction;
                if (!instruction.Calls(button))
                    continue;
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Ldarg_2);
                yield return new CodeInstruction(OpCodes.Ldarg_3);
                yield return new CodeInstruction(OpCodes.Ldarg_S, (byte)4);
                yield return Call(nameof(PrepareRowSelection));
                buttons++;
            }
            if (buttons != 1)
                throw new InvalidOperationException("The native Mods selection anchor could not be located.");
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "GetModIndex", typeof(ModMetaData))]
    private static class SelectIndex
    {
        private static void Postfix(Page_ModsConfig __instance, ModMetaData mod, ref int __result)
        {
            if (mod != null && Views.TryGetValue(__instance, out var view) && view.projecting)
                __result = view.VisibleList(mod.Active).IndexOf(mod);
        }
    }
}
