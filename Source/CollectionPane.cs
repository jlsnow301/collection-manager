using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionPane
{
    private string input = "";
    private string message;
    private string lastCheckedInput;
    private long autoCheckAt;
    private ulong checkingInput;
    private ulong selected;
    private ulong managedSelection;
    private bool addingCollection;
    private Vector2 collectionsScroll;
    private Vector2 modsScroll;
    private CollectionModFilter modFilter;
    private WorkshopCollection filteredCollection;
    private readonly List<WorkshopMember> filteredMods = new();
    private readonly List<WorkshopMember> nestedCollections = new();
    private readonly CollectionSubscriptionSelection subscriptions = new();
    private WorkshopCollection subscriptionCollection;
    private string ignoreError;
    private readonly Dictionary<WorkshopCollection, string> subscriptionSummaries = new(ReferenceEqualityComparer.Instance);
    private long refreshModStatesAt;
    private bool steamOnline;
    private string query = "";

    internal ulong Selected => selected;

    internal bool Draw(Rect rect, CollectionProfile profile, string search, AddonsPage addons)
    {
        var openManager = false;
        Widgets.BeginGroup(rect);
        Widgets.Label(new Rect(0, 0, rect.width, 24), "In Collection");
        if (profile.LoadError is { } error)
            Widgets.Label(new Rect(0, 28, rect.width, 90), error);
        else
        {
            RefreshModStates();
            if (profile.Get(selected) == null)
                Select(profile.All.Count == 0 ? 0 : profile.All[0].Id);
            if (query != search)
            {
                query = search;
                filteredCollection = null;
                modsScroll = default;
            }

            var picker = new Rect(0, 27, rect.width - 87, 27);
            var title = profile.Get(selected)?.Title;
            if (Widgets.ButtonText(picker, title == null ? "Select collection" : $"{title.Truncate(picker.width - 27)} ▾", active: profile.All.Count != 0))
            {
                var options = new List<FloatMenuOption>(profile.All.Count);
                foreach (var collection in profile.All)
                    options.Add(new FloatMenuOption(collection.Title, () => Select(collection.Id)));
                Find.WindowStack.Add(new FloatMenu(options));
            }
            if (title != null)
                TooltipHandler.TipRegion(picker, title);
            var manage = new Rect(rect.width - 82, 27, 82, 27);
            if (Widgets.ButtonText(manage, "Manage…"))
            {
                managedSelection = selected;
                collectionsScroll = default;
                openManager = true;
            }
            TooltipHandler.TipRegion(manage, "Add a collection URL, follow suggestions, or manage followed collections");
            DrawMods(new Rect(0, 60, rect.width, rect.height - 60), profile, addons);
        }
        Widgets.EndGroup();
        return openManager;
    }

    internal bool DrawManager(Rect rect, CollectionProfile profile)
    {
        var back = Widgets.ButtonText(new Rect(0, 0, 145, 30), "‹ Back to Addons");
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(163, 0, rect.width - 163, 34), "Manage collections");
        Text.Font = GameFont.Small;
        Widgets.DrawLineHorizontal(0, 40, rect.width);

        RefreshModStates();
        UpdateCheck(profile);
        var libraryWidth = Math.Min(336, rect.width * 0.42f);
        const float top = 54;
        const float gap = 24;
        var height = rect.height - top;
        Widgets.DrawLineVertical(libraryWidth + gap / 2, top, height);
        DrawLibrary(new Rect(0, top, libraryWidth, height), profile);
        var detailsX = libraryWidth + gap;
        var view = DrawDetails(new Rect(detailsX, top, rect.width - detailsX, height), profile);
        Text.Font = oldFont;
        return back || view;
    }

    private void DrawLibrary(Rect rect, CollectionProfile profile)
    {
        if (Widgets.ButtonText(new Rect(rect.x, rect.y, rect.width, 30), addingCollection ? "Hide collection lookup" : "+ Add collection"))
            addingCollection = !addingCollection;

        var listY = rect.y + 40;
        if (addingCollection)
            listY = DrawLookup(listY, rect.width, profile);

        var entries = profile.Entries;
        if (entries.Count == 0)
        {
            managedSelection = 0;
            Widgets.Label(new Rect(rect.x, listY, rect.width, 44), "No collections yet.");
            return;
        }

        if (FindManagedEntry(entries).Id == 0)
            managedSelection = profile.All.Count == 0 ? entries[0].Id : profile.All[0].Id;

        var listHeight = rect.yMax - listY;
        if (listHeight <= 0)
            return;

        const float rowHeight = 32;
        const float headingHeight = 27;
        var headings = (entries[0].Followed == null && entries[0].SuggestedBy == null ? 1 : 0) +
            (profile.All.Count == 0 ? 0 : 1) + (entries[^1].SuggestedBy == null ? 0 : 1);
        var contentHeight = entries.Count * rowHeight + headings * headingHeight;
        var rowWidth = rect.width - 16;
        collectionsScroll.y = Math.Clamp(collectionsScroll.y, 0, Math.Max(0, contentHeight - listHeight));
        Widgets.BeginScrollView(new Rect(rect.x, listY, rect.width, listHeight), ref collectionsScroll,
            new Rect(0, 0, rowWidth, contentHeight));
        var y = 0f;
        string section = null;
        foreach (var item in entries)
        {
            var nextSection = item.Followed != null ? "Following" : item.SuggestedBy != null ? "Suggested" : "Checked";
            if (nextSection != section)
            {
                section = nextSection;
                Widgets.Label(new Rect(0, y, rowWidth, headingHeight), section);
                y += headingHeight;
            }

            var row = new Rect(0, y, rowWidth, rowHeight - 2);
            y += rowHeight;
            if (row.yMax < collectionsScroll.y || row.y >= collectionsScroll.y + listHeight)
                continue;

            if (managedSelection == item.Id)
                Widgets.DrawHighlightSelected(row);
            else
                Widgets.DrawHighlightIfMouseover(row);
            var title = profile.Change(item.Id) == null ? item.Title : $"{item.Title} · Updated";
            Widgets.Label(new Rect(7, row.y + 4, rowWidth - 14, 24), title.Truncate(rowWidth - 14));
            TooltipHandler.TipRegion(row, title);
            if (Widgets.ButtonInvisible(row))
                managedSelection = item.Id;
        }
        Widgets.EndScrollView();
    }

    private CollectionListEntry FindManagedEntry(IReadOnlyList<CollectionListEntry> entries)
    {
        foreach (var item in entries)
            if (item.Id == managedSelection)
                return item;
        return default;
    }

    private void UpdateCheck(CollectionProfile profile)
    {
        if (checkingInput == 0 || profile.IsChecking(checkingInput))
            return;

        if (input == lastCheckedInput)
        {
            message = profile.Error(checkingInput);
            if (message == null)
            {
                managedSelection = checkingInput;
                collectionsScroll = default;
            }
        }
        checkingInput = 0;
    }

    private float DrawLookup(float y, float width, CollectionProfile profile)
    {
        Widgets.Label(new Rect(0, y, width, 24), "Steam collection URL or ID");
        var fieldY = y + 25;
        var nextInput = Widgets.TextField(new Rect(0, fieldY, width - 70, 29), input, 512);
        if (nextInput != input)
        {
            input = nextInput;
            lastCheckedInput = null;
            message = null;
            autoCheckAt = Environment.TickCount64 + 450;
        }
        var check = Widgets.ButtonText(new Rect(width - 64, fieldY, 64, 29), "Check", active: checkingInput == 0);
        if (checkingInput == 0)
        {
            if (check)
            {
                if (WorkshopCollections.TryParseId(input, out var requestedId))
                    Check(profile, requestedId);
                else
                    message = "Enter a Steam Workshop collection URL or ID.";
            }
            else if (lastCheckedInput != input && Environment.TickCount64 >= autoCheckAt &&
                input.Contains("://", StringComparison.Ordinal) && WorkshopCollections.TryParseId(input, out var id))
            {
                Check(profile, id);
            }
        }
        var status = profile.Progress(checkingInput) ?? message;
        var statusY = fieldY + 35;
        if (status == null)
            return statusY;

        var statusHeight = Text.CalcHeight(status, width);
        Widgets.Label(new Rect(0, statusY, width, statusHeight), status);
        return statusY + statusHeight + 5;
    }

    private bool DrawDetails(Rect rect, CollectionProfile profile)
    {
        var item = FindManagedEntry(profile.Entries);
        if (item.Id == 0)
        {
            Widgets.Label(rect, "Add a collection or select one to see its details.");
            return false;
        }

        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(rect.x, rect.y, rect.width, 34), item.Title.Truncate(rect.width));
        Text.Font = oldFont;
        TooltipHandler.TipRegion(new Rect(rect.x, rect.y, rect.width, 34), item.Title);

        var checking = profile.IsChecking(item.Id);
        var status = profile.Progress(item.Id) ?? profile.Error(item.Id);
        var y = rect.y + 44;
        if (item.Followed is not { } followed)
        {
            var source = item.SuggestedBy == null ? "Checked · Ready to follow" : $"Suggested by {item.SuggestedBy}";
            y = DrawDetailLine(rect, y, source);
            if (status != null)
                y = DrawDetailLine(rect, y, status);
            if (Widgets.ButtonText(new Rect(rect.x, y + 12, 110, 30), "Follow", active: !checking))
                profile.Follow(item.Id);
            return false;
        }

        y = DrawDetailLine(rect, y, SubscriptionSummary(followed));
        if (status != null)
            y = DrawDetailLine(rect, y, checking ? status : $"{status} Showing the saved list.");
        if (profile.Change(item.Id) != null)
        {
            if (Widgets.ButtonText(new Rect(rect.x, y + 4, 156, 28), "Review changes"))
                CollectionsIntegration.OpenChanges(profile, item.Id);
            y += 38;
        }

        y += 12;
        if (Widgets.ButtonText(new Rect(rect.x, y, 148, 30), "View in Addons"))
        {
            if (selected != item.Id)
                Select(item.Id);
            return true;
        }
        if (Widgets.ButtonText(new Rect(rect.x + 156, y, 88, 30), "Recheck", active: !checking))
            profile.Recheck(item.Id);
        if (Widgets.ButtonText(new Rect(rect.x, y + 42, 112, 28), "Unfollow…", active: !checking))
        {
            var id = item.Id;
            Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
                $"Unfollow {item.Title}? This will not unsubscribe from any mods.", () => profile.Unfollow(id), destructive: true));
        }
        return false;
    }

    private static float DrawDetailLine(Rect rect, float y, string text)
    {
        var height = Text.CalcHeight(text, rect.width);
        Widgets.Label(new Rect(rect.x, y, rect.width, height), text);
        return y + height + 6;
    }

    private string SubscriptionSummary(WorkshopCollection collection)
    {
        if (subscriptionSummaries.TryGetValue(collection, out var summary))
            return summary;

        var total = 0;
        var subscribed = 0;
        foreach (var member in collection.Members)
        {
            if (member.IsCollection)
                continue;
            total++;
            if (steamOnline && CollectionsIntegration.IsSubscribed(member.Id))
                subscribed++;
        }

        summary = steamOnline ? $"{subscribed} / {total} subscribed" : $"{total} mods · Steam offline";
        subscriptionSummaries.Add(collection, summary);
        return summary;
    }

    private void RefreshModStates()
    {
        var online = CollectionsIntegration.SteamOnline;
        var now = Environment.TickCount64;
        if (online == steamOnline && now < refreshModStatesAt)
            return;

        steamOnline = online;
        refreshModStatesAt = now + 1000;
        subscriptionSummaries.Clear();
        filteredCollection = null;
        subscriptionCollection = null;
    }

    private static string FilterLabel(CollectionModFilter filter) => filter switch
    {
        CollectionModFilter.Missing => "Missing",
        CollectionModFilter.IgnoredOnly => "Ignored",
        _ => "All"
    };

    private FloatMenuOption FilterOption(CollectionModFilter filter) => new(FilterLabel(filter), () =>
    {
        if (modFilter == filter)
            return;
        modFilter = filter;
        filteredCollection = null;
        modsScroll = default;
    });

    private void RefreshVisibleMembers(WorkshopCollection collection, CollectionProfile profile)
    {
        if (filteredCollection == collection)
            return;
        CollectionModFilters.Apply(collection.Members, filteredMods, nestedCollections, modFilter,
            static id => CollectionsIntegration.Installed(id) != null, profile.IsIgnored, query);
        filteredCollection = collection;
    }

    private void DrawMods(Rect rect, CollectionProfile profile, AddonsPage addons)
    {
        var collection = profile.Get(selected);
        var width = rect.width;
        if (collection == null)
        {
            Widgets.Label(new Rect(rect.x, rect.y, width, 45), "Select a collection to see its mods.");
            return;
        }

        var y = rect.y;
        var filterButton = new Rect(rect.x, y, width, 26);
        if (Widgets.ButtonText(filterButton, $"{FilterLabel(modFilter)} ▾"))
        {
            Find.WindowStack.Add(new FloatMenu([
                FilterOption(CollectionModFilter.Missing),
                FilterOption(CollectionModFilter.All),
                FilterOption(CollectionModFilter.IgnoredOnly)
            ]));
        }
        TooltipHandler.TipRegion(filterButton, "Missing shows uninstalled mods, excluding ignored mods. Use Ignored to review or unignore mods.");
        y += 32;
        var controlsHeight = 0f;
        if (profile.IgnoreLoadError is { } loadError)
        {
            Widgets.Label(new Rect(rect.x, y, width, 42), loadError);
            y += 44;
        }
        else if (modFilter != CollectionModFilter.IgnoredOnly)
        {
            if (subscriptionCollection != collection)
            {
                subscriptions.Refresh(collection.Members, profile.IsIgnored, CollectionsIntegration.CanSubscribe);
                subscriptionCollection = collection;
            }
            controlsHeight = width < 300 ? 58 : 28;
            DrawSubscriptionControls(new Rect(rect.x, rect.yMax - controlsHeight, width, controlsHeight));
        }
        if (ignoreError != null)
        {
            Widgets.Label(new Rect(rect.x, y, width, 26), ignoreError);
            y += 30;
        }
        var listHeight = rect.yMax - y - controlsHeight - 5;
        if (listHeight <= 0)
            return;
        RefreshVisibleMembers(collection, profile);

        const float rowHeight = 45;
        const float headerHeight = 26;
        var nestedHeight = nestedCollections.Count == 0 ? 0 : headerHeight + nestedCollections.Count * rowHeight + 8;
        var modsTop = nestedHeight + headerHeight;
        var rowWidth = width - 16;
        var contentHeight = modsTop + Math.Max(1, filteredMods.Count) * rowHeight;
        modsScroll.y = Math.Clamp(modsScroll.y, 0, Math.Max(0, contentHeight - listHeight));
        Widgets.BeginScrollView(new Rect(rect.x, y, width, listHeight), ref modsScroll,
            new Rect(0, 0, rowWidth, contentHeight));
        var scrollTop = modsScroll.y;
        var scrollBottom = scrollTop + listHeight;
        if (nestedHeight > 0 && scrollTop < nestedHeight)
        {
            Widgets.Label(new Rect(0, 0, rowWidth, headerHeight), "Nested collections");
            var first = Math.Max(0, (int)MathF.Floor((scrollTop - headerHeight) / rowHeight));
            var last = Math.Min(nestedCollections.Count, (int)MathF.Ceiling((scrollBottom - headerHeight) / rowHeight));
            for (var index = first; index < last; index++)
                DrawNestedCollection(nestedCollections[index], rowWidth, headerHeight + index * rowHeight, profile);
        }

        Widgets.Label(new Rect(0, nestedHeight, rowWidth, headerHeight), "Mods");
        if (filteredMods.Count == 0)
        {
            var empty = query.Length != 0 ? "No collection mods match this search."
                : modFilter == CollectionModFilter.IgnoredOnly ? "No ignored mods in this collection."
                : modFilter == CollectionModFilter.Missing ? "No missing mods in this collection."
                : "This collection has no mods.";
            Widgets.Label(new Rect(0, modsTop, rowWidth, rowHeight), empty);
        }
        var firstMod = Math.Max(0, (int)MathF.Floor((scrollTop - modsTop) / rowHeight));
        var lastMod = Math.Min(filteredMods.Count, (int)MathF.Ceiling((scrollBottom - modsTop) / rowHeight));
        for (var index = firstMod; index < lastMod; index++)
            DrawMod(filteredMods[index], rowWidth, modsTop + index * rowHeight, profile, addons);
        Widgets.EndScrollView();
    }

    private void DrawNestedCollection(WorkshopMember member, float width, float y, CollectionProfile profile)
    {
        const float actionWidth = 84;
        var title = new Rect(0, y, width - actionWidth - 4, 29);
        Widgets.Label(title, member.Title.Truncate(title.width));
        TooltipHandler.TipRegion(title, member.Title);

        var button = new Rect(width - actionWidth, y + 2, actionWidth, 25);
        if (profile.Get(member.Id) != null)
        {
            if (Widgets.ButtonText(button, "View"))
                Select(member.Id);
        }
        else if (!member.Available)
        {
            Widgets.Label(button, "Unavailable");
        }
        else if (Widgets.ButtonText(button, profile.IsChecking(member.Id) ? "Checking…" : "Follow", active: !profile.IsChecking(member.Id)))
        {
            profile.Follow(member.Id);
        }
    }

    private void DrawSubscriptionControls(Rect rect)
    {
        if (Widgets.ButtonText(new Rect(rect.x, rect.y, 72, 26), "Select all",
                active: subscriptions.SelectedCount != subscriptions.EligibleCount))
            subscriptions.SetAll(true);
        if (Widgets.ButtonText(new Rect(rect.x + 76, rect.y, 52, 26), "Clear", active: subscriptions.SelectedCount > 0))
            subscriptions.SetAll(false);

        var button = rect.height > 28 ? new Rect(rect.x, rect.y + 30, rect.width, 26)
            : new Rect(rect.x + 132, rect.y, rect.width - 132, 26);
        var label = !steamOnline ? "Steam offline" : subscriptions.SelectedCount == 0 ? "Subscribe"
            : subscriptions.SelectedCount == subscriptions.EligibleCount ? "Subscribe to all" : $"Subscribe to {subscriptions.SelectedCount}";
        if (Widgets.ButtonText(button, label, active: steamOnline && subscriptions.SelectedCount > 0))
        {
            foreach (var id in subscriptions.SelectedIds())
                CollectionsIntegration.Subscribe(id);
            subscriptionCollection = null;
        }
        TooltipHandler.TipRegion(button, "Subscribe to selected mods in this collection, including mods hidden by search or filters. This does not enable them.");
    }

    private void DrawMod(WorkshopMember member, float width, float y, CollectionProfile profile, AddonsPage addons)
    {
        const float titleX = 23;
        const float ignoreWidth = 66;
        var canIgnore = profile.IgnoreLoadError == null;
        var ignored = canIgnore && profile.IsIgnored(member.Id);
        var installed = CollectionsIntegration.Installed(member.Id);
        var status = ignored ? "Ignored" : installed != null ? (installed.Active ? "Enabled" : "Disabled")
            : !member.Available ? "Unavailable" : CollectionsIntegration.SubscriptionStatus(member.Id) ?? "Not subscribed";
        var titleEnd = width;
        Widgets.DrawHighlightIfMouseover(new Rect(0, y, width, 43));
        if (canIgnore)
        {
            var ignoreButton = new Rect(width - ignoreWidth, y + 7, ignoreWidth, 26);
            if (Widgets.ButtonText(ignoreButton, ignored ? "Unignore" : "Ignore"))
            {
                var saved = profile.SetIgnored(member.Id, !ignored);
                ignoreError = saved ? null : "Could not save ignored mods.";
                if (saved)
                {
                    filteredCollection = null;
                    subscriptionCollection = null;
                }
            }
            titleEnd = ignoreButton.x - 4;
        }

        if (!ignored && canIgnore && modFilter != CollectionModFilter.IgnoredOnly && subscriptions.IsEligible(member.Id))
        {
            var checkedForSubscription = subscriptions.IsSelected(member.Id);
            Widgets.Checkbox(0, y + 5, ref checkedForSubscription, size: 18);
            subscriptions.SetSelected(member.Id, checkedForSubscription);
        }
        var title = new Rect(titleX, y, titleEnd - titleX, 23);
        Widgets.Label(title, member.Title.Truncate(title.width));
        var subtitle = new Rect(titleX, y + 21, title.width, 21);
        var previousColor = GUI.color;
        GUI.color = installed?.Active == true && !ignored ? new Color(0.64f, 0.85f, 0.66f) : Color.grey;
        Widgets.Label(subtitle, status.Truncate(subtitle.width));
        GUI.color = previousColor;
        var error = ignored ? null : CollectionsIntegration.SubscriptionError(member.Id);
        var detailsRect = new Rect(title.x, y, title.width, 43);
        TooltipHandler.TipRegion(detailsRect, error == null ? member.Title : $"{member.Title}\n{error}");
        addons.DrawCollectionModActions(detailsRect, member, installed);
    }

    private void Check(CollectionProfile profile, ulong id)
    {
        lastCheckedInput = input;
        message = null;
        if (profile.Get(id) != null)
        {
            managedSelection = id;
            message = "You already follow this collection.";
            return;
        }
        checkingInput = id;
        profile.Check(id);
    }

    private void Select(ulong id)
    {
        if (selected != id)
        {
            subscriptions.SetAll(true);
            subscriptionCollection = null;
            modFilter = CollectionModFilter.Missing;
            ignoreError = null;
        }
        selected = id;
        modsScroll = default;
    }
}
