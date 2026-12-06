using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class AddonsPage(Page_ModsConfig page)
{
    private delegate void DrawList(Page_ModsConfig page, Rect area, List<ModMetaData> mods,
        ref Vector2 scroll, ref int group, Action<int, int> reorder);

    private static readonly ConditionalWeakTable<Page_ModsConfig, AddonsPage> Views = new();
    private static readonly AccessTools.FieldRef<Page_ModsConfig, QuickSearchWidget> Search = Field<QuickSearchWidget>("quickSearchWidget");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, string> Filter = Field<string>("filter");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, bool> ListsDirty = Field<bool>("modListsDirty");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, Vector2> EnabledScroll = Field<Vector2>("activeModListScrollPosition");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, Vector2> DisabledScroll = Field<Vector2>("inactiveModListScrollPosition");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, int> EnabledGroup = Field<int>("activeGroupId");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, int> DisabledGroup = Field<int>("inactiveGroupId");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, ModMetaData> Selection = Field<ModMetaData>("primarySelectedMod");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, List<ModMetaData>> SelectedMods = Field<List<ModMetaData>>("selectedMods");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, int> SelectedIndex = Field<int>("lastSelectedIndex");
    private static readonly AccessTools.FieldRef<Page_ModsConfig, bool> SaveChanges = Field<bool>("saveChanges");
    private static readonly Func<Page_ModsConfig, (List<ModMetaData>, List<ModMetaData>)> ModLists = Bind<Func<Page_ModsConfig, (List<ModMetaData>, List<ModMetaData>)>>("ModListsInOrder");
    private static readonly DrawList ModList = Bind<DrawList>("DoModList");
    private static readonly Action<Page_ModsConfig, Rect> BottomButtons = Bind<Action<Page_ModsConfig, Rect>>("DoBottomButtons", [typeof(Rect)]);
    private static readonly Action<Page_ModsConfig, Rect, ModMetaData> ModInfo = Bind<Action<Page_ModsConfig, Rect, ModMetaData>>("DoModInfo");
    private static readonly Action<Page_ModsConfig, ModMetaData> Disable = Bind<Action<Page_ModsConfig, ModMetaData>>("TrySetModInactive");
    private static readonly Color DividerColor = new(0.35f, 0.39f, 0.45f);
    private static readonly Action<int, int> NoReorder = static (_, _) => { };
    private readonly CollectionPane collections = new();
    private readonly Action<int, int> reorder = Bind<Action<int, int>>("onReorderedAction", page);
    private readonly Action<int, int, int, int> moveBetween = Bind<Action<int, int, int, int>>("onMultiReorderedAction", page);
    private readonly List<int> groups = [-1, -1];
    private readonly AddonsPaneWidths widths = new();
    private readonly List<ModMetaData> disabledInCollection = new();
    private readonly HashSet<ulong> disabledCollectionModIds = new();
    private WorkshopCollection disabledCollection;
    private ulong disabledCollectionId;
    private int dragging;
    private float dragOffset;
    private bool managingCollections;
    private bool restoreCloseX;

    private static AccessTools.FieldRef<Page_ModsConfig, T> Field<T>(string name) => AccessTools.FieldRefAccess<Page_ModsConfig, T>(name);
    private static T Bind<T>(string name, Type[] parameters = null) where T : Delegate =>
        AccessTools.DeclaredMethod(typeof(Page_ModsConfig), name, parameters).CreateDelegate<T>();
    private static T Bind<T>(string name, Page_ModsConfig page) where T : Delegate =>
        AccessTools.DeclaredMethod(typeof(Page_ModsConfig), name).CreateDelegate<T>(page);

    private static void DrawPage(Page_ModsConfig page, Rect rect) => Views.GetValue(page, static key => new AddonsPage(key)).Draw(rect);

    private void Draw(Rect rect)
    {
        const float header = 50;
        const float nativeButtonsWidth = 508;
        const float saveWidth = 200;
        const float buttonHeight = 30;
        var wrapFooter = rect.width < nativeButtonsWidth + saveWidth + 12;
        var footerY = rect.height - (wrapFooter ? 68 : buttonHeight);
        var paneHeight = footerY - header - 14;
        var (first, second) = ResizePanes(rect.width, header, paneHeight);
        var collectionWidth = first;
        var disabledX = first + AddonsPaneWidths.Gap;
        var enabledX = second + AddonsPaneWidths.Gap * 2;
        var disabledWidth = second - first;
        var enabledWidth = rect.width - enabledX;

        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, 110, 32), "Addons");
        Text.Font = GameFont.Small;
        var searchRect = new Rect(113, 1, rect.width - 302, 29);
        var search = Search(page);
        search.OnGUI(searchRect);
        TooltipHandler.TipRegion(searchRect, "Search all three panes by mod name");
        var query = search.filter.Text.Trim();
        if (Filter(page) != query)
        {
            Filter(page) = query;
            ListsDirty(page) = true;
            EnabledScroll(page) = DisabledScroll(page) = default;
        }
        var profile = CollectionsIntegration.Profile;
        var review = profile.Changes.Count == 0 ? "Review changes" : $"Review changes ({profile.Changes.Count})";
        if (Widgets.ButtonText(new Rect(rect.width - 176, 1, 146, 29), review, active: profile.Changes.Count != 0))
            CollectionsIntegration.OpenChanges(profile, collections.Selected);
        Widgets.DrawLineHorizontal(0, 39, rect.width, DividerColor);

        if (collections.Draw(new Rect(0, header, collectionWidth, paneHeight), profile, query))
        {
            managingCollections = true;
            restoreCloseX = page.doCloseX;
            page.doCloseX = false;
        }
        Widgets.Label(new Rect(disabledX, header, disabledWidth, 24), "Disabled".Translate());
        DrawDisabledCollectionPicker(new Rect(disabledX, header + 27, disabledWidth, 27), profile);
        Widgets.Label(new Rect(enabledX, header, enabledWidth, 24), "Enabled".Translate());
        Widgets.Label(new Rect(enabledX, header + 27, enabledWidth, 26), "Load order · drag to reorder");

        var (enabled, disabled) = ModLists(page);
        const float listTop = header + 57;
        var listHeight = paneHeight + header - listTop - 38;
        ModList(page, new Rect(disabledX, listTop, disabledWidth, listHeight), disabled,
            ref DisabledScroll(page), ref DisabledGroup(page), NoReorder);
        if (disabledCollection != null && disabled.Count == 0)
            Widgets.Label(new Rect(disabledX, listTop + 8, disabledWidth, 44),
                query.Length == 0 ? "No disabled mods in this collection." : "No disabled mods match this search.");
        ModList(page, new Rect(enabledX, listTop, enabledWidth, listHeight), enabled,
            ref EnabledScroll(page), ref EnabledGroup(page), reorder);
        groups[0] = EnabledGroup(page);
        groups[1] = DisabledGroup(page);
        ReorderableWidget.NewMultiGroup(groups, moveBetween);

        var selection = Selection(page);
        if (Widgets.ButtonText(new Rect(disabledX, listTop + listHeight + 6, disabledWidth, 28), "Selected mod details", active: selection != null))
            Find.WindowStack.Add(new ModDetails(page));
        if (Widgets.ButtonText(new Rect(enabledX, listTop + listHeight + 6, enabledWidth, 28), "ResolveModOrder".Translate()))
        {
            ModsConfig.TrySortMods();
            ListsDirty(page) = true;
        }
        Widgets.DrawLineHorizontal(0, footerY - 7, rect.width, DividerColor);
        BottomButtons(page, new Rect(0, footerY, nativeButtonsWidth, buttonHeight));
        if (Widgets.ButtonText(new Rect(rect.width - saveWidth, rect.height - buttonHeight, saveWidth, buttonHeight), "SaveModChanges".Translate()))
        {
            SaveChanges(page) = true;
            page.Close();
        }
    }

    private void BackToAddons()
    {
        managingCollections = false;
        page.doCloseX = restoreCloseX;
    }

    private void DrawDisabledCollectionPicker(Rect rect, CollectionProfile profile)
    {
        var title = disabledCollection?.Title ?? "All disabled mods";
        if (Widgets.ButtonText(rect, $"{title.Truncate(rect.width - 27)} ▾", active: profile.All.Count != 0))
        {
            var options = new List<FloatMenuOption>(profile.All.Count + 1)
            {
                new("All disabled mods", () => disabledCollectionId = 0)
            };
            foreach (var collection in profile.All)
                options.Add(new FloatMenuOption(collection.Title, () => disabledCollectionId = collection.Id));
            Find.WindowStack.Add(new FloatMenu(options));
        }
        TooltipHandler.TipRegion(rect, $"Filter disabled mods by collection\n{title}");
    }

    private List<ModMetaData> FilterDisabled(List<ModMetaData> disabled, bool rebuilt)
    {
        var collection = disabledCollectionId == 0 ? null : CollectionsIntegration.Profile.Get(disabledCollectionId);
        var changed = !ReferenceEquals(collection, disabledCollection);
        if (changed)
        {
            disabledCollection = collection;
            DisabledScroll(page) = default;
            if (collection != null)
                CollectionModFilters.CollectModIds(collection, disabledCollectionModIds);
            else
                disabledCollectionId = 0;
        }

        if (collection != null && (rebuilt || changed))
        {
            disabledInCollection.Clear();
            foreach (var mod in disabled)
                if (disabledCollectionModIds.Contains((ulong)mod.GetPublishedFileId()))
                    disabledInCollection.Add(mod);
        }

        var visible = collection == null ? disabled : disabledInCollection;
        if (changed || (collection != null && rebuilt))
        {
            var selectedMods = SelectedMods(page);
            for (var index = selectedMods.Count - 1; index >= 0; index--)
                if (!selectedMods[index].Active && !visible.Contains(selectedMods[index]))
                    selectedMods.RemoveAt(index);
            if (Selection(page) is { Active: false } selected)
            {
                var index = visible.IndexOf(selected);
                if (index < 0 && visible.Count != 0)
                    page.SelectMod(visible[0]);
                else
                    SelectedIndex(page) = index;
            }
        }
        return visible;
    }

    private static bool HasDisabledCollection(Page_ModsConfig page) =>
        Views.TryGetValue(page, out var view) && view.disabledCollection != null;

    private (float First, float Second) ResizePanes(float width, float y, float height)
    {
        var (first, second) = widths.Get(width);
        var firstHandle = new Rect(first, y, AddonsPaneWidths.Gap, height);
        var secondHandle = new Rect(second + AddonsPaneWidths.Gap, y, AddonsPaneWidths.Gap, height);
        var current = Event.current;
        switch (current.type)
        {
            case EventType.MouseDown when current.button == 0:
                if (firstHandle.Contains(current.mousePosition))
                {
                    dragging = 1;
                    dragOffset = current.mousePosition.x - firstHandle.x;
                }
                else if (secondHandle.Contains(current.mousePosition))
                {
                    dragging = 2;
                    dragOffset = current.mousePosition.x - secondHandle.x;
                }
                if (dragging != 0)
                    current.Use();
                break;
            case EventType.MouseDrag when dragging != 0:
                widths.Move(width, dragging, current.mousePosition.x - dragOffset - (dragging - 1) * AddonsPaneWidths.Gap);
                current.Use();
                break;
            case EventType.MouseUp when dragging != 0 && current.button == 0:
                dragging = 0;
                current.Use();
                break;
        }
        DrawDivider(firstHandle);
        DrawDivider(secondHandle);
        return (first, second);
    }

    private static void DrawDivider(Rect handle)
    {
        Widgets.DrawBoxSolid(new Rect(handle.center.x, handle.y, 1, handle.height), DividerColor);
        Widgets.DrawHighlightIfMouseover(handle);
        TooltipHandler.TipRegion(handle, "Drag to resize panes");
    }

    private sealed class ModDetails(Page_ModsConfig page) : Window
    {
        public override Vector2 InitialSize => new(Math.Min(700, UI.screenWidth - 24), Math.Min(690, UI.screenHeight - 24));

        public override void PreOpen()
        {
            doCloseX = true;
            closeOnAccept = false;
            absorbInputAroundWindow = true;
            base.PreOpen();
        }

        public override void DoWindowContents(Rect rect)
        {
            if (Selection(page) is { } mod)
                ModInfo(page, new Rect(0, 0, rect.width - 24, rect.height), mod);
        }
    }

    [HarmonyPatch(typeof(Window), "SetInitialSizeAndPosition")]
    private static class InitialPageSize
    {
        private static void Postfix(Window __instance)
        {
            if (__instance is not Page_ModsConfig)
                return;
            var width = Math.Min(1510, UI.screenWidth - 16);
            var height = Math.Min(900, UI.screenHeight - 16);
            __instance.windowRect = new Rect((UI.screenWidth - width) / 2f, (UI.screenHeight - height) / 2f, width, height);
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), nameof(Page_ModsConfig.DoWindowContents))]
    private static class NativePageDrawing
    {
        private static bool Prefix(Page_ModsConfig __instance, Rect rect)
        {
            if (!Views.TryGetValue(__instance, out var view) || !view.managingCollections)
                return true;

            if (view.collections.DrawManager(rect, CollectionsIntegration.Profile))
                view.BackToAddons();
            return false;
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var code = instructions.ToList();
            var beginGroup = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.BeginGroup), [typeof(Rect)]);
            var endGroup = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.EndGroup), Type.EmptyTypes);
            var start = code.FindIndex(instruction => instruction.Calls(beginGroup)) + 1;
            var end = code.FindIndex(start, instruction => instruction.Calls(endGroup));
            if (start == 0 || end < start || code.Count(instruction => instruction.Calls(beginGroup)) != 1 ||
                code.Count(instruction => instruction.Calls(endGroup)) != 1)
                throw new InvalidOperationException("The native Addons drawing block could not be located.");

            code.RemoveRange(start, end - start);
            code.InsertRange(start, [new(OpCodes.Ldarg_0), new(OpCodes.Ldarg_1),
                new(OpCodes.Call, AccessTools.DeclaredMethod(typeof(AddonsPage), nameof(DrawPage)))]);
            return code;
        }
    }

    [HarmonyPatch(typeof(Page), nameof(Page.OnCancelKeyPressed))]
    private static class ManageCancel
    {
        private static bool Prefix(Page __instance)
        {
            if (__instance is not Page_ModsConfig page || !Views.TryGetValue(page, out var view) || !view.managingCollections)
                return true;

            view.BackToAddons();
            Event.current.Use();
            return false;
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "ModListsInOrder")]
    private static class NativeCollectionLists
    {
        private static void Prefix(Page_ModsConfig __instance, out bool __state) => __state = ListsDirty(__instance);

        private static void Postfix(Page_ModsConfig __instance, bool __state,
            ref (List<ModMetaData>, List<ModMetaData>) __result)
        {
            if (Views.TryGetValue(__instance, out var view))
                __result.Item2 = view.FilterDisabled(__result.Item2, __state);
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "GetModIndex", typeof(ModMetaData))]
    private static class NativeDisabledIndex
    {
        private static bool Prefix(Page_ModsConfig __instance, ModMetaData mod, ref int __result)
        {
            if (mod == null || mod.Active || !Views.TryGetValue(__instance, out var view) || view.disabledCollection == null)
                return true;
            __result = view.disabledInCollection.IndexOf(mod);
            return false;
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "DoModList")]
    private static class NativeListWidths
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var getWidth = AccessTools.PropertyGetter(typeof(Rect), nameof(Rect.width));
            var replaced = 0;
            var inactiveGroup = AccessTools.DeclaredField(typeof(Page_ModsConfig), "inactiveGroupId");
            var showDownloads = AccessTools.DeclaredMethod(typeof(NativeListWidths), nameof(ShowDownloads));
            var readInactiveGroup = false;
            var filteredDownloads = false;
            foreach (var instruction in instructions)
            {
                if (instruction.opcode == OpCodes.Ldc_R4 && instruction.operand is 250f)
                {
                    instruction.opcode = OpCodes.Ldarga_S;
                    instruction.operand = (byte)1;
                    yield return instruction;
                    yield return new CodeInstruction(OpCodes.Call, getWidth);
                    replaced++;
                }
                else
                {
                    yield return instruction;
                }
                if (readInactiveGroup && instruction.opcode == OpCodes.Ceq)
                {
                    yield return new CodeInstruction(OpCodes.Ldarg_0);
                    yield return new CodeInstruction(OpCodes.Call, showDownloads);
                    filteredDownloads = true;
                }
                readInactiveGroup = instruction.LoadsField(inactiveGroup);
            }
            if (replaced != 2 || !filteredDownloads)
                throw new InvalidOperationException("The native Addons list layout could not be located.");
        }

        private static bool ShowDownloads(bool inactive, Page_ModsConfig page) => inactive && !HasDisabledCollection(page);
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "DoModRow")]
    private static class NativeRowActions
    {
        private static void Prefix(Page_ModsConfig __instance, ref Rect r, ModMetaData mod, int index, bool isDragged)
        {
            if (isDragged || mod == null)
                return;
            const float actionWidth = 28;
            r.width -= actionWidth;
            if (ReorderableWidget.Dragging)
                return;
            if (!mod.Active && HasDisabledCollection(__instance) && Event.current is { type: EventType.MouseUp, button: 0, control: true, shift: true } click &&
                r.Contains(click.mousePosition) && (Selection(__instance)?.Active != false || SelectedIndex(__instance) < 0))
                SelectedIndex(__instance) = index;
            var button = new Rect(r.xMax + 2, r.y + 1, actionWidth - 4, r.height - 2);
            TooltipHandler.TipRegion(button, mod.Active ? "Disable" : "Enable");
            if (!Widgets.ButtonText(button, mod.Active ? "‹" : "›"))
                return;
            if (mod.Active)
                Disable(__instance, mod);
            else
                CollectionsIntegration.Enable(__instance, mod);
        }
    }
}
