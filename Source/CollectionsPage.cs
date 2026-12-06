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
    private bool modsPageDrewShadow;
    private ulong selected;
    private Vector2 collectionsScroll;
    private bool showingLookup;
    private string input = "";
    private string lastCheckedInput;
    private string lookupMessage;
    private long autoCheckAt;
    private ulong checkingInput;

    internal CollectionsPage(Page_ModsConfig modsPage)
    {
        this.modsPage = modsPage;
        pane = new CollectionPane(modsPage, profile);
        layer = modsPage.layer;
        closeOnCancel = true;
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

        if (profile.LoadError is { } error)
        {
            DrawDetailLine(rect, 44, error);
            Text.Font = oldFont;
            return;
        }

        UpdateLookup();
        var item = SelectedEntry();
        pane.SetCollection(item.Followed ?? item.Preview);
        DrawToolbar(rect.width);
        const float dividerY = 40;
        Widgets.DrawLineHorizontal(0, dividerY, rect.width);
        var top = showingLookup ? DrawLookup(dividerY + 9, rect.width) + 8 : dividerY + 14;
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

    private void DrawToolbar(float width)
    {
        var add = new Rect(width - 133, 0, 133, 30);
        var review = new Rect(add.x - 162, 0, 154, 30);
        var reviewCount = profile.Changes.Count;
        var reviewLabel = reviewCount == 0 ? "Review changes" : $"Review changes ({reviewCount})";
        if (Widgets.ButtonText(review, reviewLabel, active: reviewCount != 0))
            CollectionsIntegration.OpenChanges(profile, profile.Change(selected) != null ? selected : 0);
        if (Widgets.ButtonText(add, showingLookup ? "Hide lookup" : "+ Add collection"))
            showingLookup = !showingLookup;
        if (!pane.HasCollection)
            return;

        var count = pane.UnavailableCount;
        var invalid = new Rect(review.x - 138, 0, 130, 30);
        if (Widgets.ButtonText(invalid, $"Invalid ({count})"))
            pane.ShowInvalid();
        TooltipHandler.TipRegion(invalid, "Show unavailable Workshop items.");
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
            Widgets.Label(new Rect(7, row.y + 4, rowWidth - 14, 24), title.Truncate(rowWidth - 14));
            TooltipHandler.TipRegion(row, item.SuggestedBy is { } source ? $"{title}\nSuggested by {source}" : title);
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
        Find.WindowStack.Add(new FloatMenu([
            new(following ? "Unfollow" : "Follow", canToggle ? () => ToggleFollowing(item) : null),
            new("View in Steam", () => CollectionsIntegration.ViewInSteam(item.Id)),
            new("View in browser", () => CollectionsIntegration.ViewInBrowser(item.Id))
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

    private void UpdateLookup()
    {
        if (checkingInput == 0 || profile.IsChecking(checkingInput))
            return;
        if (input == lastCheckedInput)
        {
            lookupMessage = profile.Error(checkingInput);
            if (lookupMessage == null)
            {
                Select(checkingInput);
                showingLookup = false;
                collectionsScroll = default;
            }
        }
        checkingInput = 0;
    }

    private float DrawLookup(float y, float width)
    {
        Widgets.Label(new Rect(0, y, width, 24), "Steam collection URL or ID");
        var fieldY = y + 25;
        var nextInput = Widgets.TextField(new Rect(0, fieldY, width - 70, 29), input, 512);
        if (nextInput != input)
        {
            input = nextInput;
            lastCheckedInput = null;
            lookupMessage = null;
            autoCheckAt = Environment.TickCount64 + 450;
        }
        var check = Widgets.ButtonText(new Rect(width - 64, fieldY, 64, 29), "Check", active: checkingInput == 0);
        if (checkingInput == 0)
        {
            if (check)
            {
                if (WorkshopCollections.TryParseId(input, out var requestedId))
                    Check(requestedId);
                else
                    lookupMessage = "Enter a Steam Workshop collection URL or ID.";
            }
            else if (lastCheckedInput != input && Environment.TickCount64 >= autoCheckAt &&
                input.Contains("://", StringComparison.Ordinal) && WorkshopCollections.TryParseId(input, out var id))
            {
                Check(id);
            }
        }
        var status = profile.Progress(checkingInput) ?? lookupMessage;
        var statusY = fieldY + 35;
        return status == null ? statusY : DrawDetailLine(new Rect(0, 0, width, 0), statusY, status);
    }

    private void Check(ulong id)
    {
        lastCheckedInput = input;
        lookupMessage = null;
        if (profile.Get(id) != null)
        {
            Select(id);
            lookupMessage = "You already follow this collection.";
            return;
        }
        if (profile.GetUnfollowed(id) != null)
        {
            Select(id);
            showingLookup = false;
            return;
        }
        checkingInput = id;
        profile.Check(id);
    }

    private void DrawDetails(Rect rect, CollectionListEntry item)
    {
        if (item.Id == 0)
        {
            Widgets.Label(rect, "Add a collection or select one to see its details.");
            return;
        }

        Text.Font = GameFont.Medium;
        var title = new Rect(rect.x, rect.y, rect.width, Text.CalcHeight(item.Title, rect.width));
        Widgets.Label(title, item.Title);
        Text.Font = GameFont.Small;
        TooltipHandler.TipRegion(title, item.Title);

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
            : item.SuggestedBy is { } source ? $"Suggested by {source}" : "Workshop preview";
        var y = title.yMax + 6;
        var actionWidth = following || retry ? 174 : 82;
        var actionX = rect.xMax - actionWidth;
        var overview = new Rect(rect.x, y + 3, actionX - rect.x - 8, 24);
        Widgets.Label(overview, summary.Truncate(overview.width));
        TooltipHandler.TipRegion(overview, summary);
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
