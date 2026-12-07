using System;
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
    private readonly CollectionAuthorCatalog authors = new();
    private bool modsPageDrewShadow;
    private ulong selected;
    private Vector2 collectionsScroll;

    internal CollectionsPage(Page_ModsConfig modsPage)
    {
        this.modsPage = modsPage;
        pane = new CollectionPane(modsPage, profile);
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
        modsPageDrewShadow = modsPage.drawShadow;
        modsPage.drawShadow = false;
    }

    public override void PostClose()
    {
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
        if (stacked)
        {
            var halfWidth = Math.Max(0, (width - gap) / 2);
            var review = new Rect(0, 0, halfWidth, 30);
            if (Widgets.ButtonText(review, reviewLabel, active: reviewCount != 0))
                CollectionsIntegration.OpenChanges(profile, profile.Change(selected) != null ? selected : 0);
            TooltipHandler.TipRegion(review, "Review queued collection changes without changing Steam.");
            var add = new Rect(halfWidth + gap, 0, halfWidth, 30);
            if (Widgets.ButtonText(add, "+ Add collection"))
                Find.WindowStack.Add(new CollectionLookupDialog(profile, SelectLookupResult));
            if (showInvalid || showIgnored)
            {
                var both = showInvalid && showIgnored;
                var rowWidth = both ? halfWidth : Math.Min(160, width);
                var rowY = 36;
                if (showInvalid)
                {
                    var invalid = new Rect(0, rowY, rowWidth, 30);
                    if (Widgets.ButtonText(invalid, $"Invalid ({pane.UnavailableCount})"))
                        pane.ShowInvalid();
                    TooltipHandler.TipRegion(invalid, "Show unavailable Workshop items.");
                }
                if (showIgnored)
                {
                    var ignored = new Rect(both ? rowWidth + gap : 0, rowY, rowWidth, 30);
                    if (Widgets.ButtonText(ignored, $"Ignored ({ignoredCount})"))
                        CollectionChangesDialog.OpenIgnored(profile);
                    TooltipHandler.TipRegion(ignored, $"Manage {ignoredCount} always-ignored mods.");
                }
                return 66;
            }
            return 30;
        }

        var x = width - requiredWidth;
        if (showInvalid)
        {
            var invalid = new Rect(x, 0, invalidWidth, 30);
            if (Widgets.ButtonText(invalid, $"Invalid ({pane.UnavailableCount})"))
                pane.ShowInvalid();
            TooltipHandler.TipRegion(invalid, "Show unavailable Workshop items.");
            x += invalidWidth + gap;
        }
        var reviewButton = new Rect(x, 0, reviewWidth, 30);
        if (Widgets.ButtonText(reviewButton, reviewLabel, active: reviewCount != 0))
            CollectionsIntegration.OpenChanges(profile, profile.Change(selected) != null ? selected : 0);
        TooltipHandler.TipRegion(reviewButton, "Review queued collection changes without changing Steam.");
        x += reviewWidth + gap;
        if (showIgnored)
        {
            var ignored = new Rect(x, 0, ignoredWidth, 30);
            if (Widgets.ButtonText(ignored, $"Ignored ({ignoredCount})"))
                CollectionChangesDialog.OpenIgnored(profile);
            TooltipHandler.TipRegion(ignored, $"Manage {ignoredCount} always-ignored mods.");
            x += ignoredWidth + gap;
        }
        var addButton = new Rect(width - addWidth, 0, addWidth, 30);
        if (Widgets.ButtonText(addButton, "+ Add collection"))
            Find.WindowStack.Add(new CollectionLookupDialog(profile, SelectLookupResult));
        return 30;
    }

    private CollectionListEntry SelectedEntry()
    {
        var entries = profile.Entries;
        if (selected != 0)
            foreach (var entry in entries)
                if (entry.Id == selected)
                    return entry;

        var preferred = profile.All.Count == 0 ? (entries.Count == 0 ? 0 : entries[0].Id) : profile.All[0].Id;
        Select(preferred);
        foreach (var entry in entries)
            if (entry.Id == preferred)
                return entry;
        return default;
    }

    private void Select(ulong id)
    {
        if (selected == id)
            return;
        selected = id;
        pane.ResetSelection();
    }

    private void DrawLibrary(Rect rect)
    {
        if (authors.HasRecommendations)
        {
            var button = new Rect(rect.x, rect.y, rect.width, 30);
            if (Widgets.ButtonText(button, "Recommendations"))
                authors.OpenRecommendations(modsPage, profile, SelectLookupResult);
            rect.yMin += 36;
            if (rect.height <= 0)
                return;
        }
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
            var title = profile.Change(item.Id) == null ? item.Title : $"{item.Title} · Updated";
            if (item.SuggestedBy != null)
                title = CollectionProvenance.InlineText(title);
            Widgets.Label(new Rect(7, row.y + 4, rowWidth - 14, 24), title.Truncate(rowWidth - 14));
            TooltipHandler.TipRegion(row, item.SuggestedBy is { } parent
                ? $"{CollectionProvenance.Nested(parent, followed: true)}\n{title}" : title);
            DrawCollectionMenu(row, item);
            if (Widgets.ButtonInvisible(row))
                Select(item.Id);
        }
        Widgets.EndScrollView();
    }

    private void DrawCollectionMenu(Rect row, CollectionListEntry item)
    {
        if (Event.current is not { type: EventType.MouseUp, button: 1 } || !Mouse.IsOver(row))
            return;
        Event.current.Use();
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

    private void DrawCollectionExtras(Rect rect, ref float y, ulong id, bool canAppend)
    {
        var hasInfo = authors.HasInfo(id);
        if (!canAppend && !hasInfo)
            return;

        var both = canAppend && hasInfo;
        var width = Math.Min(168, both ? (rect.width - 6) / 2 : rect.width);
        var x = rect.x;
        if (canAppend)
        {
            if (Widgets.ButtonText(new Rect(x, y, width, 28), "Preview append…"))
                Find.WindowStack.Add(new CollectionAppendDialog(modsPage, profile, [id]));
            x += width + 6;
        }
        if (hasInfo)
        {
            var info = new Rect(x, y, width, 28);
            if (Mouse.IsOver(info))
                TooltipHandler.TipRegion(info, authors.InfoTooltip(id));
            if (Widgets.ButtonText(info, "Author info"))
                authors.OpenInfo(id);
        }
        y += 36;
    }

    private void DrawDetails(Rect rect, CollectionListEntry item)
    {
        if (item.Id == 0)
        {
            Widgets.Label(rect, "Add a collection or select one to see its details.");
            return;
        }

        Text.Font = GameFont.Medium;
        var titleText = item.SuggestedBy == null ? item.Title : CollectionProvenance.InlineText(item.Title);
        var title = new Rect(rect.x, rect.y, rect.width, Text.CalcHeight(titleText, rect.width));
        Widgets.Label(title, titleText);
        Text.Font = GameFont.Small;
        var suggestion = item.SuggestedBy is { } parent ? CollectionProvenance.Nested(parent, followed: true) : null;
        TooltipHandler.TipRegion(title, suggestion == null ? titleText : $"{suggestion}\n{titleText}");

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
        var overview = new Rect(rect.x, y + 3, actionX - rect.x - 8, 24);
        Widgets.Label(overview, summary.Truncate(overview.width));
        TooltipHandler.TipRegion(overview, collection != null && suggestion != null ? $"{suggestion}\n{summary}" : summary);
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
        DrawCollectionExtras(rect, ref y, item.Id, canAppend: collection != null);
        Widgets.DrawLineHorizontal(rect.x, y, rect.width);
        y += 6;
        if (collection != null && y < rect.yMax && pane.Draw(new Rect(rect.x, y, rect.width, rect.yMax - y)) is > 0 and var nestedId)
            Select(nestedId);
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
