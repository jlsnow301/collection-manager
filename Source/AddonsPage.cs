using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Steamworks;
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
    private static readonly Action<Page_ModsConfig, List<ModMetaData>> SelectUp = Bind<Action<Page_ModsConfig, List<ModMetaData>>>("OnUpKey");
    private static readonly Action<Page_ModsConfig, List<ModMetaData>> SelectDown = Bind<Action<Page_ModsConfig, List<ModMetaData>>>("OnDownKey");
    private static readonly Color DividerColor = new(0.35f, 0.39f, 0.45f);
    private static readonly Action<int, int> NoReorder = static (_, _) => { };
    private readonly CollectionPane collections = new();
    private ModDetails details;
    private Page_ModsConfig NativePage => page;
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
    private bool? emptyKeyboardPane;
    private bool KeyboardPaneEnabled => emptyKeyboardPane ?? Selection(page)?.Active ?? true;

    private static AccessTools.FieldRef<Page_ModsConfig, T> Field<T>(string name) => AccessTools.FieldRefAccess<Page_ModsConfig, T>(name);
    private static T Bind<T>(string name, Type[] parameters = null) where T : Delegate =>
        AccessTools.DeclaredMethod(typeof(Page_ModsConfig), name, parameters).CreateDelegate<T>();
    private static T Bind<T>(string name, Page_ModsConfig page) where T : Delegate =>
        AccessTools.DeclaredMethod(typeof(Page_ModsConfig), name).CreateDelegate<T>(page);

    private static void DrawPage(Page_ModsConfig page, Rect rect) => Views.GetValue(page, static key => new AddonsPage(key)).Draw(rect);

    private void Draw(Rect rect)
    {
        const float header = 69;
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
        Widgets.Label(new Rect(0, 43, rect.width, 23), "↑/↓ Select   ←/→ Switch list   Space Enable/disable   Enter Details");

        if (collections.Draw(new Rect(0, header, collectionWidth, paneHeight), profile, query, this))
        {
            details?.Close(doCloseSound: false);
            managingCollections = true;
            restoreCloseX = page.doCloseX;
            page.doCloseX = false;
        }
        var (enabled, disabled) = ModLists(page);
        HandleListKeys(search, enabled, disabled);
        var keyboardPaneEnabled = KeyboardPaneEnabled;
        DrawListHeading(new Rect(disabledX, header, disabledWidth, 24), "Disabled".Translate(), !keyboardPaneEnabled);
        DrawDisabledCollectionPicker(new Rect(disabledX, header + 27, disabledWidth, 27), profile);
        DrawListHeading(new Rect(enabledX, header, enabledWidth, 24), "Enabled".Translate(), keyboardPaneEnabled);
        Widgets.Label(new Rect(enabledX, header + 27, enabledWidth, 26), "Load order · drag to reorder");

        const float listTop = header + 57;
        var listHeight = paneHeight + header - listTop - 38;
        ModList(page, new Rect(disabledX, listTop, disabledWidth, listHeight + 38), disabled,
            ref DisabledScroll(page), ref DisabledGroup(page), NoReorder);
        if (disabledCollection != null && disabled.Count == 0)
            Widgets.Label(new Rect(disabledX, listTop + 8, disabledWidth, 44),
                query.Length == 0 ? "No disabled mods in this collection." : "No disabled mods match this search.");
        ModList(page, new Rect(enabledX, listTop, enabledWidth, listHeight), enabled,
            ref EnabledScroll(page), ref EnabledGroup(page), reorder);
        groups[0] = EnabledGroup(page);
        groups[1] = DisabledGroup(page);
        ReorderableWidget.NewMultiGroup(groups, moveBetween);

        if (Widgets.ButtonText(new Rect(enabledX, listTop + listHeight + 6, enabledWidth, 28), "ResolveModOrder".Translate()))
        {
            ModsConfig.TrySortMods();
            ListsDirty(page) = true;
        }
        Widgets.DrawLineHorizontal(0, footerY - 7, rect.width, DividerColor);
        BottomButtons(page, new Rect(0, footerY, Math.Min(rect.width, nativeButtonsWidth), buttonHeight));
        if (Widgets.ButtonText(new Rect(rect.width - saveWidth, rect.height - buttonHeight, saveWidth, buttonHeight), "SaveModChanges".Translate()))
        {
            SaveChanges(page) = true;
            page.Close();
        }
    }

    private static void DrawListHeading(Rect rect, string label, bool focused)
    {
        if (focused)
            Widgets.DrawHighlightSelected(rect);
        rect.xMin += 4;
        Widgets.Label(rect, label);
    }

    private void HandleListKeys(QuickSearchWidget search, List<ModMetaData> enabled, List<ModMetaData> disabled)
    {
        var input = Event.current;
        if (input.type != EventType.KeyDown || input.control || input.alt || input.command ||
            search.CurrentlyFocused() || !Find.WindowStack.CurrentWindowGetsInput || ReorderableWidget.Dragging)
            return;

        var key = input.keyCode;
        var vertical = key is KeyCode.UpArrow or KeyCode.DownArrow;
        if ((!vertical && input.shift) || key is not (KeyCode.UpArrow or KeyCode.DownArrow or KeyCode.LeftArrow or
            KeyCode.RightArrow or KeyCode.Space or KeyCode.Return or KeyCode.KeypadEnter) ||
            Find.WindowStack.WindowOfType<FloatMenu>() != null)
            return;

        input.Use();
        var enabledPane = key switch
        {
            KeyCode.LeftArrow => false,
            KeyCode.RightArrow => true,
            _ => KeyboardPaneEnabled
        };
        var mods = enabledPane ? enabled : disabled;
        var selected = Selection(page);
        var index = selected != null && SelectedMods(page).Contains(selected) ? mods.IndexOf(selected) : -1;
        var target = KeyboardTargetIndex(key, index, mods.Count);
        if (target < 0)
        {
            if (mods.Count == 0 && key is KeyCode.LeftArrow or KeyCode.RightArrow)
                emptyKeyboardPane = enabledPane;
            return;
        }

        if (key == KeyCode.Space)
        {
            SetModEnabled(page, mods[target], !enabledPane);
            return;
        }
        if (key is KeyCode.Return or KeyCode.KeypadEnter)
        {
            ShowDetails();
            return;
        }

        emptyKeyboardPane = null;
        if (target != index)
        {
            if (input.shift && index >= 0)
            {
                SelectedIndex(page) = index;
                (key == KeyCode.UpArrow ? SelectUp : SelectDown)(page, mods);
            }
            else
                page.SelectMod(mods[target]);
        }
        details?.SetItem(0, null, true);
    }

    private static int KeyboardTargetIndex(KeyCode key, int index, int count) => count == 0 ? -1 : key switch
    {
        KeyCode.UpArrow => index < 0 ? count - 1 : Math.Max(0, index - 1),
        KeyCode.DownArrow => Math.Min(count - 1, index + 1),
        KeyCode.LeftArrow or KeyCode.RightArrow => Math.Max(0, index),
        _ => index
    };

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

    internal void DrawCollectionModActions(Rect rect, WorkshopMember member, ModMetaData installed)
    {
        if (IsContextClick(rect))
            ShowRowMenu(member.Id);
        if (!Widgets.ButtonInvisible(rect))
            return;
        if (installed == null)
            ShowDetails(member.Id, member.Title, member.Available);
        else
        {
            emptyKeyboardPane = null;
            if (Selection(page) != installed)
                page.SelectMod(installed);
            ShowDetails();
        }
    }

    private void ShowDetails(ulong workshopId = 0, string title = null, bool available = true)
    {
        if (details != null)
        {
            details.SetItem(workshopId, title, available);
            return;
        }

        details = new ModDetails(this);
        details.SetItem(workshopId, title, available);
        Find.WindowStack.Add(details);
    }

    private static bool IsContextClick(Rect rect) =>
        Event.current is { type: EventType.MouseUp, button: 1 } && Mouse.IsOver(rect);

    private static void ShowRowMenu(ulong id, bool showUnsubscribe = false, ModMetaData mod = null, Page_ModsConfig page = null)
    {
        var options = new List<FloatMenuOption>(mod != null ? 3 : showUnsubscribe ? 2 : 1);
        if (mod != null)
        {
            var enable = !mod.Active;
            options.Add(new FloatMenuOption(enable ? "Enable" : "Disable", () => SetModEnabled(page, mod, enable)));
        }
        if (showUnsubscribe)
            options.Add(new FloatMenuOption("Unsubscribe".Translate(), CollectionsIntegration.CanUnsubscribe(id)
                ? () => ConfirmUnsubscribe(id, mod) : null));
        options.Add(new FloatMenuOption("View in Steam", id != 0 ? () => OpenInSteam(id) : null));
        Event.current.Use();
        Find.WindowStack.Add(new FloatMenu(options));
    }

    private static void SetModEnabled(Page_ModsConfig page, ModMetaData mod, bool enable)
    {
        if (enable)
            CollectionsIntegration.Enable(page, mod);
        else
            Disable(page, mod);
    }

    private static void ConfirmUnsubscribe(ulong id, ModMetaData mod)
    {
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation("ConfirmUnsubscribeFrom".Translate(mod?.Name ?? id.ToString()), () =>
        {
            if (CollectionsIntegration.SetSubscription(id, subscribe: false) && mod != null)
                mod.enabled = false;
        }, destructive: true));
    }

    private static void OpenInSteam(ulong id) => SteamUtility.OpenWorkshopPage(new PublishedFileId_t(id));

    private static (Rect Main, Rect Details) WindowRects(float screenWidth, float screenHeight, bool withDetails)
    {
        const float gap = 8;
        var availableWidth = screenWidth - 16;
        var height = Math.Min(900, screenHeight - 16);
        var detailWidth = withDetails ? Math.Min(480, (availableWidth - gap) * 0.30f) : 0;
        var width = Math.Min(1510, availableWidth - (withDetails ? detailWidth + gap : 0));
        var x = (screenWidth - width - (withDetails ? detailWidth + gap : 0)) / 2f;
        var y = (screenHeight - height) / 2f;
        return (new Rect(x, y, width, height), new Rect(x + width + gap, y, detailWidth, height * 0.75f));
    }

    private sealed class ModDetails : Window
    {
        private readonly AddonsPage owner;
        private readonly WindowLayer parentLayer;
        private ulong workshopId;
        private string title;
        private bool available;

        internal ModDetails(AddonsPage owner)
        {
            this.owner = owner;
            parentLayer = owner.NativePage.layer;
            owner.NativePage.layer = WindowLayer.GameUI;
            doCloseX = true;
            closeOnAccept = false;
            focusWhenOpened = false;
        }

        internal void SetItem(ulong id, string name, bool isAvailable)
        {
            workshopId = id;
            title = name;
            available = isAvailable;
        }

        protected override void SetInitialSizeAndPosition()
        {
            var rects = WindowRects(UI.screenWidth, UI.screenHeight, withDetails: true);
            owner.NativePage.windowRect = rects.Main;
            windowRect = rects.Details;
        }

        public override void PostClose()
        {
            owner.details = null;
            owner.NativePage.layer = parentLayer;
            owner.NativePage.windowRect = WindowRects(UI.screenWidth, UI.screenHeight, withDetails: false).Main;
        }

        public override void DoWindowContents(Rect rect)
        {
            if (workshopId == 0)
            {
                if (Selection(owner.NativePage) is { } mod)
                    ModInfo(owner.NativePage, new Rect(0, 0, rect.width - 8, rect.height), mod);
                else
                    Close(doCloseSound: false);
                return;
            }

            Text.Font = GameFont.Medium;
            var titleHeight = Text.CalcHeight(title, rect.width);
            Widgets.Label(new Rect(0, 0, rect.width, titleHeight), title);
            Text.Font = GameFont.Small;
            var status = !available ? "Unavailable" : CollectionsIntegration.SubscriptionStatus(workshopId) ?? "Not subscribed";
            Widgets.Label(new Rect(0, titleHeight + 8, rect.width, 24), status);
            if (Widgets.ButtonText(new Rect(0, titleHeight + 42, 130, 30), "View in Steam"))
                OpenInSteam(workshopId);
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), nameof(Page_ModsConfig.PostClose))]
    private static class ClosePageDetails
    {
        private static void Prefix(Page_ModsConfig __instance)
        {
            if (Views.TryGetValue(__instance, out var view))
                view.details?.Close(doCloseSound: false);
        }
    }

    [HarmonyPatch(typeof(Window), "SetInitialSizeAndPosition")]
    private static class InitialPageSize
    {
        private static void Postfix(Window __instance)
        {
            if (__instance is Page_ModsConfig page)
                page.windowRect = WindowRects(UI.screenWidth, UI.screenHeight,
                    Views.TryGetValue(page, out var view) && view.details != null).Main;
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
            var getEvent = AccessTools.PropertyGetter(typeof(Event), nameof(Event.current));
            var beginGroup = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.BeginGroup), [typeof(Rect)]);
            var endGroup = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.EndGroup), Type.EmptyTypes);
            var start = code.FindIndex(instruction => instruction.Calls(getEvent));
            var begin = code.FindIndex(instruction => instruction.Calls(beginGroup));
            var end = code.FindIndex(instruction => instruction.Calls(endGroup));
            var up = AccessTools.DeclaredMethod(typeof(Page_ModsConfig), "OnUpKey");
            var down = AccessTools.DeclaredMethod(typeof(Page_ModsConfig), "OnDownKey");
            if (start < 0 || begin <= start || end <= begin || code.Count(instruction => instruction.Calls(beginGroup)) != 1 ||
                !code.GetRange(start, begin - start).Any(instruction => instruction.Calls(up)) ||
                !code.GetRange(start, begin - start).Any(instruction => instruction.Calls(down)))
                throw new InvalidOperationException("The native Addons keyboard and drawing blocks could not be located.");

            var loadRect = new CodeInstruction(OpCodes.Ldarg_1).MoveLabelsFrom(code[start]);
            code.RemoveRange(start, end - start);
            code.InsertRange(start, [loadRect, new(OpCodes.Call, beginGroup), new(OpCodes.Ldarg_0), new(OpCodes.Ldarg_1),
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
        private static void Prefix(Page_ModsConfig __instance, Rect r, ModMetaData mod, List<ModMetaData> list, int index, bool isDragged)
        {
            if (isDragged || mod == null)
                return;
            if (ReorderableWidget.Dragging)
                return;
            if (IsContextClick(r))
                ShowRowMenu(mod.OnSteamWorkshop ? (ulong)mod.GetPublishedFileId() : 0, showUnsubscribe: true, mod, __instance);
            if (Event.current is { type: EventType.MouseUp, button: 0, control: true, shift: true } click &&
                r.Contains(click.mousePosition) && ((uint)SelectedIndex(__instance) >= (uint)list.Count ||
                    Selection(__instance)?.Active != mod.Active))
            {
                SelectedIndex(__instance) = index;
            }
        }

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var button = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.ButtonInvisible), [typeof(Rect), typeof(bool)]);
            var select = AccessTools.DeclaredMethod(typeof(NativeRowActions), nameof(SelectRow));
            var count = 0;
            foreach (var instruction in instructions)
            {
                if (!instruction.Calls(button))
                {
                    yield return instruction;
                    continue;
                }
                count++;
                yield return new CodeInstruction(OpCodes.Ldarg_0).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Call, select);
            }
            if (count != 1)
                throw new InvalidOperationException("The native Addons row selection button could not be located.");
        }

        private static bool SelectRow(Rect rect, bool mouseoverSound, Page_ModsConfig page)
        {
            if (!Widgets.ButtonInvisible(rect, mouseoverSound))
                return false;
            if (!ReorderableWidget.Dragging && Views.TryGetValue(page, out var view))
            {
                view.emptyKeyboardPane = null;
                view.ShowDetails();
            }
            return true;
        }
    }

    [HarmonyPatch(typeof(Page_ModsConfig), "DoModRowDownloading", typeof(Rect), typeof(int), typeof(Verse.Steam.WorkshopItem_Downloading))]
    private static class DownloadingRowActions
    {
        private static void Prefix(Page_ModsConfig __instance, Rect r, Verse.Steam.WorkshopItem_Downloading item)
        {
            if (IsContextClick(r))
                ShowRowMenu((ulong)item.PublishedFileId, showUnsubscribe: true);
            r.xMin += 28;
            r.xMax -= r.height;
            if (Widgets.ButtonInvisible(r, doMouseoverSound: false) && Views.TryGetValue(__instance, out var view))
                view.ShowDetails((ulong)item.PublishedFileId, $"Workshop mod {item.PublishedFileId}");
        }
    }
}
