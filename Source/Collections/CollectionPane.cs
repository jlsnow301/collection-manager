using System;
using System.Collections.Generic;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionPane(CollectionProfile profile)
{
    private const float RowHeight = 43;
    private const float HeadingHeight = 26;
    private readonly List<WorkshopMember> filteredMods = new();
    private readonly List<WorkshopMember> nestedCollections = new();
    private readonly CollectionSubscriptionSelection subscriptions = new();
    private readonly QuickSearchWidget search = new();
    private readonly Func<ulong, bool> isIgnored = profile.IsIgnored;
    private WorkshopCollection collection;
    private CollectionModFilter filter;
    private Vector2 scroll;
    private string query = "";
    private string summary;
    private string ignoreError;
    private long refreshAt;
    private long ignoreVersion = -1;
    private long installedVersion = -1;
    private long subscriptionVersion = -1;
    private bool dispatchingSubscriptions;
    private bool canReadSteamState;
    private bool steamOnline;
    private bool filterDirty = true;
    private int? hiddenSelected;

    internal bool HasCollection => collection != null;
    internal int UnavailableCount { get; private set; }
    internal string SubscriptionSummary
    {
        get
        {
            RefreshModStates();

            return summary;
        }
    }

    internal void SetCollection(WorkshopCollection next)
    {
        if (ReferenceEquals(collection, next))
            return;

        collection = next;
        UnavailableCount = next == null ? 0 : CollectionModFilters.CountUnavailable(next.Members);
        summary = null;
        filterDirty = true;
    }

    internal void ResetSelection()
    {
        subscriptions.SetAll(true);
        ignoreError = null;
        SetFilter(CollectionModFilter.Missing);
        scroll = default;
    }

    internal void ShowInvalid()
    {
        search.Reset();
        SetFilter(CollectionModFilter.Invalid);
    }

    internal ulong Draw(Rect rect)
    {
        RefreshModStates();
        const float filterWidth = 116;
        var filterButton = new Rect(rect.x, rect.y, filterWidth, 26);
        if (Widgets.ButtonText(filterButton, $"{filter} ▾"))
            Find.WindowStack.Add(new FloatMenu([
                FilterOption(CollectionModFilter.Missing), FilterOption(CollectionModFilter.Invalid),
                FilterOption(CollectionModFilter.All), FilterOption(CollectionModFilter.Ignored)
            ]));

        TooltipHandler.TipRegion(filterButton, "Missing: available, uninstalled, not ignored.\nInvalid: unavailable Workshop items.\nAll: every listed mod and nested collection.\nIgnored: mods you chose to ignore.");
        search.OnGUI(new Rect(filterButton.xMax + 8, rect.y, Math.Min(250, rect.width - filterWidth - 8), 26));
        var nextQuery = search.filter.Text?.Trim() ?? "";
        if (query != nextQuery)
        {
            query = nextQuery;
            filterDirty = true;
            scroll = default;
        }

        var y = rect.y + 33;
        var allowSubscription = profile.IgnoreLoadError == null && filter is CollectionModFilter.Missing or CollectionModFilter.All;
        if ((profile.IgnoreLoadError ?? ignoreError) is { } error)
        {
            var height = Text.CalcHeight(error, rect.width);
            Widgets.Label(new Rect(rect.x, y, rect.width, height), error);
            y += height + 5;
        }

        var controlsHeight = allowSubscription ? rect.width < 300 ? 58 : 28 : 0;
        var listHeight = rect.yMax - y - controlsHeight - 5;
        if (listHeight <= 0)
            return 0;

        if (filterDirty)
        {
            CollectionModFilters.Apply(collection.Members, filteredMods, nestedCollections, filter,
                static id => CollectionsIntegration.Installed(id) != null, isIgnored, query);
            filterDirty = false;
            hiddenSelected = null;
        }

        var nestedId = DrawMembers(new Rect(rect.x, y, rect.width, listHeight), allowSubscription);
        if (allowSubscription && nestedId == 0)
            DrawSubscriptionControls(new Rect(rect.x, rect.yMax - controlsHeight, rect.width, controlsHeight));

        return nestedId;
    }

    private ulong DrawMembers(Rect rect, bool allowSubscription)
    {
        if (filteredMods.Count == 0 && nestedCollections.Count == 0)
        {
            var empty = query.Length != 0 ? "No collection items match this search." : filter switch
            {
                CollectionModFilter.Missing => "No missing mods in this collection.",
                CollectionModFilter.Invalid => "No unavailable items in this collection.",
                CollectionModFilter.Ignored => "No ignored mods in this collection.",
                _ => "This collection is empty."
            };
            Widgets.Label(rect, empty);

            return 0;
        }

        var nestedHeight = nestedCollections.Count == 0 ? 0 : HeadingHeight + nestedCollections.Count * RowHeight;
        var modsTop = nestedHeight == 0 ? 0 : nestedHeight + 8;
        var contentHeight = filteredMods.Count == 0 ? nestedHeight : modsTop + HeadingHeight + filteredMods.Count * RowHeight;
        var rowWidth = rect.width - 16;
        scroll.y = Math.Clamp(scroll.y, 0, Math.Max(0, contentHeight - rect.height));
        Widgets.BeginScrollView(rect, ref scroll, new Rect(0, 0, rowWidth, contentHeight));
        var scrollBottom = scroll.y + rect.height;
        ulong nestedId = 0;
        if (nestedHeight > 0 && scroll.y < nestedHeight)
        {
            Widgets.Label(new Rect(0, 0, rowWidth, HeadingHeight), "Nested collections");
            var first = FirstVisible(HeadingHeight);
            var last = LastVisible(HeadingHeight, scrollBottom, nestedCollections.Count);

            for (var index = first; index < last; index++)
            {
                var member = nestedCollections[index];
                if (DrawNestedCollection(member, rowWidth, HeadingHeight + index * RowHeight, index))
                    nestedId = member.Id;
            }
        }

        if (filteredMods.Count != 0 && scrollBottom > modsTop)
        {
            Widgets.Label(new Rect(0, modsTop, rowWidth, HeadingHeight), "Mods");
            var rowTop = modsTop + HeadingHeight;
            var first = FirstVisible(rowTop);
            var last = LastVisible(rowTop, scrollBottom, filteredMods.Count);

            for (var index = first; index < last; index++)
                DrawMod(filteredMods[index], rowWidth, rowTop + index * RowHeight, index, allowSubscription);
        }

        Widgets.EndScrollView();

        return nestedId;
    }

    private int FirstVisible(float rowsTop) => Math.Max(0, (int)MathF.Floor((scroll.y - rowsTop) / RowHeight));

    private static int LastVisible(float rowsTop, float scrollBottom, int count) =>
        Math.Min(count, (int)MathF.Ceiling((scrollBottom - rowsTop) / RowHeight));

    private bool DrawNestedCollection(WorkshopMember member, float width, float y, int index)
    {
        var row = new Rect(0, y, width, RowHeight);
        CollectionWidgets.DrawBackground(row, index);
        WorkshopMenuOptions.OpenOnRightClick(row, member.Id);
        var button = new Rect(width - 84, y + 7, 84, 26);
        var followed = profile.Get(member.Id) != null;
        var title = new Rect(6, y, (followed || member.Available ? button.x - 4 : width) - 6, 23);
        var titleText = CollectionProvenance.InlineText(member.Title);
        Widgets.Label(title, titleText.Truncate(title.width));
        var checking = profile.IsChecking(member.Id);
        var progress = profile.Progress(member.Id);
        if (!member.Available || checking)
            CollectionWidgets.DrawStatus(new Rect(title.x, y + 21, title.width, 21), member.Available ? "Checking…" : "Unavailable");

        var detail = progress ?? profile.Error(member.Id);
        var tooltip = $"{CollectionProvenance.Nested(collection, profile.Get(collection.Id) != null)}\n{titleText}";
        TooltipHandler.TipRegion(new Rect(title.x, y, title.width, RowHeight), detail == null ? tooltip : $"{tooltip}\n{detail}");

        if (followed)
            return Widgets.ButtonText(button, "View");

        if (member.Available && Widgets.ButtonText(button, "Follow", active: !checking))
            profile.Follow(member.Id);

        return false;
    }

    private void DrawMod(WorkshopMember member, float width, float y, int index, bool allowSubscription)
    {
        var row = new Rect(0, y, width, RowHeight);
        CollectionWidgets.DrawBackground(row, index);
        WorkshopMenuOptions.OpenOnRightClick(row, member.Id);
        var installed = CollectionsIntegration.Installed(member.Id);
        var ignored = profile.IsIgnored(member.Id);
        var status = !member.Available ? ignored ? "Unavailable · Ignored" : "Unavailable"
            : ignored ? "Ignored"
            : CollectionsIntegration.SubscriptionStatus(member.Id, steamOnline, installed);
        var actionX = width;
        if (profile.IgnoreLoadError == null)
        {
            actionX -= 74;
            var ignoreButton = new Rect(actionX, y + 8, 74, 26);
            TooltipHandler.TipRegion(ignoreButton, ignored
                ? "Show this mod’s changes again across all followed collections."
                : "Hide additions and updates to this mod across all followed collections. Removals still appear. Steam subscriptions are unchanged.");
            if (Widgets.ButtonText(ignoreButton, ignored ? "Unignore" : "Ignore"))
            {
                var saved = profile.SetIgnored(member.Id, !ignored);
                ignoreError = saved ? null : "Could not save ignored mods.";
                RefreshModStates();
            }
        }

        if (allowSubscription && subscriptions.IsEligible(member.Id))
        {
            var selected = subscriptions.IsSelected(member.Id);
            Widgets.Checkbox(0, y + 7, ref selected, size: 18);
            if (selected != subscriptions.IsSelected(member.Id))
            {
                subscriptions.SetSelected(member.Id, selected);
                hiddenSelected = null;
            }
        }

        var title = new Rect(23, y, actionX - 27, 23);
        var titleText = CollectionProvenance.InlineText(member.Title);
        Widgets.Label(title, titleText.Truncate(title.width));
        CollectionWidgets.DrawStatus(new Rect(title.x, y + 21, title.width, 21), status,
            installed?.Active == true && !ignored && member.Available ? new Color(0.64f, 0.85f, 0.66f) : null);
        var error = ignored ? null : CollectionsIntegration.SubscriptionError(member.Id);
        TooltipHandler.TipRegion(new Rect(title.x, y, title.width, RowHeight), error == null ? titleText : $"{titleText}\n{error}");
    }

    private void DrawSubscriptionControls(Rect rect)
    {
        if (Widgets.ButtonText(new Rect(rect.x, rect.y, 72, 26), "Select all", active: subscriptions.SelectedCount != subscriptions.EligibleCount))
        {
            subscriptions.SetAll(true);
            hiddenSelected = null;
        }

        if (Widgets.ButtonText(new Rect(rect.x + 76, rect.y, 52, 26), "Clear", active: subscriptions.SelectedCount > 0))
        {
            subscriptions.SetAll(false);
            hiddenSelected = null;
        }

        var button = rect.height > 28 ? new Rect(rect.x, rect.y + 30, rect.width, 26)
            : new Rect(rect.x + 132, rect.y, rect.width - 132, 26);
        var queued = CollectionsIntegration.QueuedSubscriptionCount;
        var label = queued != 0 ? steamOnline ? $"Queued: {queued}" : $"Paused: {queued} queued"
            : !steamOnline ? "Steam offline" : subscriptions.SelectedCount == 0 ? "Subscribe"
            : (hiddenSelected ??= subscriptions.CountHidden(filteredMods)) is > 0 and var hidden
                ? $"Subscribe to {subscriptions.SelectedCount} ({hidden} hidden)"
                : $"Subscribe to {subscriptions.SelectedCount}";
        if (CollectionWidgets.ActionButton(button, label, queued == 0 && steamOnline && subscriptions.SelectedCount > 0))
            CollectionsIntegration.QueueSubscriptions(subscriptions.SelectedIds());

        TooltipHandler.TipRegion(button, queued != 0 ? "Queued Workshop requests are sent gradually at the title screen. They pause in a save or while Steam is offline."
            : subscriptions.SelectedCount == 0 && steamOnline ? "Select at least one mod to subscribe."
            : "Subscribe to selected mods, including mods hidden by search or filters. This does not enable them. Requests pause while you play.");
    }

    private FloatMenuOption FilterOption(CollectionModFilter value) => new(value.ToString(), () => SetFilter(value));

    private void SetFilter(CollectionModFilter value)
    {
        if (filter == value)
            return;

        filter = value;
        filterDirty = true;
        scroll = default;
    }

    private void RefreshModStates()
    {
        var canRead = CollectionsIntegration.CanReadSteamState;
        var online = CollectionsIntegration.SteamOnline;
        var currentIgnoreVersion = profile.IgnoreVersion;
        var currentInstalledVersion = CollectionsIntegration.InstalledVersion;
        var currentSubscriptionVersion = CollectionsIntegration.SubscriptionVersion;
        var ignoreChanged = ignoreVersion != currentIgnoreVersion;
        var installedChanged = installedVersion != currentInstalledVersion;
        if ((ignoreChanged && filter is CollectionModFilter.Missing or CollectionModFilter.Ignored) ||
            (installedChanged && filter == CollectionModFilter.Missing))
            filterDirty = true;

        var now = Environment.TickCount64;
        var dispatching = CollectionsIntegration.QueuedSubscriptionCount != 0;
        if (summary != null && online == steamOnline && canRead == canReadSteamState && !ignoreChanged && !installedChanged &&
            dispatching == dispatchingSubscriptions && (dispatching || subscriptionVersion == currentSubscriptionVersion) &&
            (!canRead || now < refreshAt))
            return;

        dispatchingSubscriptions = dispatching;
        steamOnline = online;
        canReadSteamState = canRead;
        ignoreVersion = currentIgnoreVersion;
        installedVersion = currentInstalledVersion;
        subscriptionVersion = currentSubscriptionVersion;
        refreshAt = now + 1000;

        if (collection == null)
            return;

        if (canRead)
            CollectionsIntegration.RefreshSubscriptions(now);

        subscriptions.ClearEligibility();
        hiddenSelected = null;
        var total = 0;
        var subscribed = 0;

        foreach (var member in collection.Members)
        {
            if (member.IsCollection)
                continue;

            total++;
            var isSubscribed = canRead && CollectionsIntegration.IsSubscribed(member.Id);
            if (isSubscribed)
                subscribed++;

            if (member.Available && CollectionsIntegration.CanSubscribe(profile, member.Id, online, isSubscribed))
                subscriptions.AddEligible(member.Id);
        }

        summary = !canRead ? $"{total} mods · Steam offline"
            : $"{subscribed} / {total} subscribed{(online ? "" : " · Steam offline")}";
    }
}
