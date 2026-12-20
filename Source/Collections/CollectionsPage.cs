using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionsPage : Page
{
    private readonly CollectionProfile profile = CollectionsIntegration.Profile;
    private readonly CollectionPane pane;
    private readonly Page_ModsConfig modsPage;
    private readonly Dictionary<ulong, CollectionListEntry> entriesById = new();
    private IReadOnlyList<CollectionListEntry> cachedEntries;
    private ulong selected;
    private Vector2 collectionsScroll;
    private bool modsPageDrewShadow;

    internal CollectionsPage(Page_ModsConfig modsPage)
    {
        this.modsPage = modsPage;
        pane = new CollectionPane(profile);
        layer = modsPage.layer;
        closeOnCancel = true;
        grayOutIfOtherDialogOpen = true;
    }

    public override Vector2 InitialSize => modsPage.InitialSize;
    public override string PageTitle => "Collections";
    protected override float Margin => 25f;

    public override void PostOpen()
    {
        base.PostOpen();
        profile.SetSelectedPreview(selected == 0 ? null : selected);
        modsPageDrewShadow = modsPage.drawShadow;
        modsPage.drawShadow = false;
    }

    public override void PostClose()
    {
        profile.SetSelectedPreview(null);
        modsPage.drawShadow = modsPageDrewShadow;
        base.PostClose();
    }

    public override void DoWindowContents(Rect rect)
    {
        var oldFont = Text.Font;
        DrawPageTitle(rect);
        DoBottomButtons(rect, showNext: false);
        if (!IsOpen)
        {
            Text.Font = oldFont;

            return;
        }

        rect.height = GetMainRect(rect).yMax;

        var item = profile.LoadError == null ? SelectedEntry() : default;
        pane.SetCollection(item.Followed ?? item.Preview);
        var dividerY = DrawToolbar(rect.width) + 10;
        Widgets.DrawLineHorizontal(0, dividerY, rect.width);
        var top = dividerY + 14;
        if (profile.LoadError is { } error)
        {
            DrawDetailLine(rect, top, error);
            Text.Font = oldFont;

            return;
        }

        var height = rect.height - top;
        if (height > 0)
        {
            const float gap = 24;
            var libraryWidth = Math.Min(280, rect.width * 0.28f);
            Widgets.DrawLineVertical(libraryWidth + gap / 2, top, height);
            DrawLibrary(new Rect(0, top, libraryWidth, height));
            var detailsX = libraryWidth + gap;
            DrawDetails(new Rect(detailsX, top, rect.width - detailsX, height), SelectedEntry());
        }

        Text.Font = oldFont;
    }

    private float DrawToolbar(float width)
    {
        var reviewCount = profile.Changes.Count;
        var ignoredCount = profile.IgnoredMods.Count;
        var showInvalid = pane.HasCollection;
        var showIgnored = ignoredCount != 0;
        const float gap = 6;
        const float reviewWidth = 154;
        const float addWidth = 133;
        const float invalidWidth = 130;
        const float ignoredWidth = 160;
        var requiredWidth = reviewWidth + addWidth + gap + (showInvalid ? invalidWidth + gap : 0)
            + (showIgnored ? ignoredWidth + gap : 0);
        var stacked = width < requiredWidth;

        var reviewLabel = width < 400 ? $"Review ({reviewCount})"
            : reviewCount == 0 ? "Review changes" : $"Review changes ({reviewCount})";
        var halfWidth = Math.Max(0, (width - gap) / 2);
        var rowWidth = showInvalid && showIgnored ? halfWidth : Math.Min(160, width);
        var x = width - requiredWidth;
        var invalid = stacked ? new Rect(0, 36, rowWidth, 30) : new Rect(x, 0, invalidWidth, 30);
        if (showInvalid)
        {
            if (Widgets.ButtonText(invalid, $"Invalid ({pane.UnavailableCount})"))
                pane.ShowInvalid();

            TooltipHandler.TipRegion(invalid, "Show unavailable Workshop items.");
            x += invalidWidth + gap;
        }

        var review = stacked ? new Rect(0, 0, halfWidth, 30) : new Rect(x, 0, reviewWidth, 30);
        if (Widgets.ButtonText(review, reviewLabel, active: reviewCount != 0))
            CollectionsIntegration.OpenChanges(profile, profile.Change(selected) != null ? selected : 0);

        TooltipHandler.TipRegion(review, "Review queued collection changes without changing Steam.");
        if (showIgnored)
        {
            var ignored = stacked ? new Rect(showInvalid ? rowWidth + gap : 0, 36, rowWidth, 30)
                : new Rect(x + reviewWidth + gap, 0, ignoredWidth, 30);
            if (Widgets.ButtonText(ignored, $"Ignored ({ignoredCount})"))
                CollectionChangesDialog.OpenIgnored(profile);

            TooltipHandler.TipRegion(ignored, $"Manage {ignoredCount} always-ignored mods.");
        }

        var add = stacked ? new Rect(halfWidth + gap, 0, halfWidth, 30) : new Rect(width - addWidth, 0, addWidth, 30);
        if (Widgets.ButtonText(add, "+ Add collection"))
            Find.WindowStack.Add(new CollectionLookupDialog(profile, SelectLookupResult));

        return stacked && (showInvalid || showIgnored) ? 66 : 30;
    }

    private CollectionListEntry SelectedEntry()
    {
        var entries = profile.Entries;
        if (!ReferenceEquals(entries, cachedEntries))
        {
            cachedEntries = entries;
            entriesById.Clear();

            foreach (var entry in entries)
                entriesById.Add(entry.Id, entry);
        }

        if (selected != 0 && entriesById.TryGetValue(selected, out var item))
            return item;

        var preferred = profile.All.Count == 0 ? (entries.Count == 0 ? 0 : entries[0].Id) : profile.All[0].Id;
        Select(preferred);

        return entriesById.GetValueOrDefault(preferred);
    }

    private void Select(ulong id)
    {
        if (selected == id)
            return;

        selected = id;
        profile.SetSelectedPreview(id == 0 ? null : id);
        pane.ResetSelection();
    }

    private void DrawLibrary(Rect rect)
    {
        var entries = profile.Entries;
        if (entries.Count == 0)
        {
            Widgets.Label(new Rect(rect.x, rect.y, rect.width, 44), "No collections yet.");

            return;
        }

        const float rowHeight = 32;
        var unfollowedStart = entries.Count - profile.UnfollowedCount;
        var rowCount = entries.Count + (unfollowedStart == entries.Count ? 0 : 1);
        var contentHeight = rowCount * rowHeight;
        var rowWidth = rect.width - 16;
        const string reviewLabel = "Changes to review";
        const string reviewBadge = " · " + reviewLabel;
        float? badgeWidth = null;
        collectionsScroll.y = Math.Clamp(collectionsScroll.y, 0, Math.Max(0, contentHeight - rect.height));
        Widgets.BeginScrollView(rect, ref collectionsScroll, new Rect(0, 0, rowWidth, contentHeight));
        var first = (int)(collectionsScroll.y / rowHeight);
        var last = Math.Min(rowCount, (int)MathF.Ceiling((collectionsScroll.y + rect.height) / rowHeight));

        for (var index = first; index < last; index++)
        {
            var row = new Rect(0, index * rowHeight, rowWidth, rowHeight - 2);
            if (index == unfollowedStart)
            {
                Widgets.Label(new Rect(7, row.y + 4, rowWidth - 14, 24), "Unfollowed");
                continue;
            }

            var item = entries[index > unfollowedStart ? index - 1 : index];
            if (selected == item.Id)
                Widgets.DrawHighlightSelected(row);
            else
                Widgets.DrawHighlightIfMouseover(row);

            var title = CollectionProvenance.InlineText(item.Title);
            var labelWidth = rowWidth - 14;
            string label;
            var tooltip = title;
            if (profile.Change(item.Id) != null)
            {
                badgeWidth ??= MathF.Ceiling(Text.CalcSize(reviewBadge).x);
                var titleWidth = labelWidth - badgeWidth.Value;
                label = titleWidth > 0 ? title.Truncate(titleWidth) + reviewBadge : reviewLabel.Truncate(labelWidth);
                tooltip += reviewBadge;
            }
            else
                label = title.Truncate(labelWidth);

            Widgets.Label(new Rect(7, row.y + 4, labelWidth, 24), label);
            TooltipHandler.TipRegion(row, item.SuggestedBy is { } parent
                ? $"{CollectionProvenance.Nested(parent, followed: true)}\n{tooltip}" : tooltip);
            DrawCollectionMenu(row, item);
            if (Widgets.ButtonInvisible(row))
                Select(item.Id);
        }

        Widgets.EndScrollView();
    }

    private void DrawCollectionMenu(Rect row, CollectionListEntry item)
    {
        if (!WorkshopMenuOptions.ConsumeContextClick(row, item.Id))
            return;

        var following = item.Followed != null;
        var canToggle = following || item.Unfollowed || !profile.IsChecking(item.Id);
        var options = WorkshopMenuOptions.Create(item.Id);
        Find.WindowStack.Add(new FloatMenu([
            new FloatMenuOption(following ? "Unfollow" : "Follow", canToggle ? () => ToggleFollowing(item) : null),
            .. options
        ]));
    }

    private void ToggleFollowing(CollectionListEntry item)
    {
        Select(item.Id);
        if (item.Followed != null)
            profile.Unfollow(item.Id);
        else
            profile.Follow(item.Id);
    }

    private void SelectLookupResult(ulong id)
    {
        Select(id);
        collectionsScroll = default;
    }

    private void DrawDetails(Rect rect, CollectionListEntry item)
    {
        if (item.Id == 0)
        {
            Widgets.Label(rect, "Add a collection or select one to see its details.");

            return;
        }

        Text.Font = GameFont.Medium;
        var titleText = CollectionProvenance.InlineText(item.Title);
        var title = new Rect(rect.x, rect.y, rect.width, Text.CalcHeight(titleText, rect.width));
        Widgets.Label(title, titleText);
        Text.Font = GameFont.Small;
        var suggestion = item.SuggestedBy is { } parent ? CollectionProvenance.Nested(parent, followed: true) : null;
        TooltipHandler.TipRegion(title, suggestion == null ? titleText : $"{suggestion}\n{titleText}");
        DrawCollectionMenu(title, item);

        var collection = item.Followed ?? item.Preview;
        pane.SetCollection(collection);
        var checking = !item.Unfollowed && profile.IsChecking(item.Id);
        var status = checking ? profile.Progress(item.Id) : profile.Error(item.Id);
        if (collection == null && status == null)
        {
            profile.Check(item.Id);
            status = profile.Progress(item.Id);
        }

        var following = item.Followed != null;
        var summaryPrefix = following ? "Following · " : item.Unfollowed ? "Unfollowed · " : "";
        var retry = collection == null && !checking;
        var summary = collection != null ? summaryPrefix + pane.SubscriptionSummary
            : suggestion ?? "Workshop preview";
        var y = title.yMax + 6;
        var actionWidth = following || retry ? 174 : 82;
        var actionX = rect.xMax - actionWidth;
        var overviewWidth = actionX - rect.x - (collection == null ? 8 : 144);
        var stacked = overviewWidth < 170;
        var overview = new Rect(rect.x, y + 3, stacked ? rect.width : overviewWidth, 24);
        Widgets.Label(overview, summary.Truncate(overview.width));
        TooltipHandler.TipRegion(overview, collection != null && suggestion != null ? $"{suggestion}\n{summary}" : summary);
        if (stacked)
            y += 28;
        if (collection != null)
        {
            var enable = new Rect(actionX - 136, y, 128, 28);
            if (Widgets.ButtonText(enable, "Enable mods ▾", active: !checking && profile.IgnoreLoadError == null))
                Find.WindowStack.Add(new FloatMenu([
                    new FloatMenuOption("Enable collection mods", () => PreviewActivation(collection, false)),
                    new FloatMenuOption("Enable only this collection…", () => PreviewActivation(collection, true))
                ]));
            TooltipHandler.TipRegion(enable, profile.IgnoreLoadError ?? "Preview changes for the whole collection, regardless of search or filters. Nested collections are separate.");
        }
        if (following)
        {
            if (Widgets.ButtonText(new Rect(actionX, y, 90, 28), "Unfollow"))
                ToggleFollowing(item);

            if (Widgets.ButtonText(new Rect(rect.xMax - 77, y, 77, 28), "Recheck", active: !checking))
                profile.Recheck(item.Id);
        }
        else
        {
            if (retry && Widgets.ButtonText(new Rect(actionX, y, 79, 28), "Retry"))
                profile.Check(item.Id);

            if (Widgets.ButtonText(new Rect(rect.xMax - 82, y, 82, 28), "Follow", active: !checking))
                ToggleFollowing(item);
        }

        y += 37;
        if (status != null)
            y = DrawDetailLine(rect, y, !checking && following ? $"{status} Showing the saved list." : status);

        Widgets.DrawLineHorizontal(rect.x, y, rect.width);
        y += 6;
        if (collection != null && y < rect.yMax && pane.Draw(new Rect(rect.x, y, rect.width, rect.yMax - y)) is > 0 and var nestedId)
            Select(nestedId);
    }

    private void PreviewActivation(WorkshopCollection collection, bool only)
    {
        var ignoreVersion = profile.IgnoreVersion;
        var plan = new CollectionActivation(collection, only, profile.IsIgnored);
        Find.WindowStack.Add(new CollectionActivationDialog(collection, only, plan, () =>
        {
            var current = SelectedEntry();
            if (!IsOpen || !modsPage.IsOpen || !ReferenceEquals(collection, current.Followed ?? current.Preview)
                || profile.IgnoreVersion != ignoreVersion || profile.IgnoreLoadError != null || !plan.TryApply())
                return false;

            AddonsPage.ShowAll(modsPage);
            Close();
            return true;
        }));
    }

    private static float DrawDetailLine(Rect rect, float y, string text)
    {
        var height = Text.CalcHeight(text, rect.width);
        Widgets.Label(new Rect(rect.x, y, rect.width, height), text);

        return y + height + 6;
    }

    [HarmonyPatch(typeof(Window), nameof(Window.WindowOnGUI))]
    private static class HideModsBehindCollections
    {
        private static bool Prefix(Window __instance) => __instance is not Page_ModsConfig mods ||
            Find.WindowStack.WindowOfType<CollectionsPage>()?.modsPage != mods;
    }
}
