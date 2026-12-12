using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionChangesDialog(CollectionProfile profile, ulong initiallySelected, bool openIgnored = false) : Window
{
    private bool managingIgnored = openIgnored;
    private bool reviewRefreshedThisFrame;
    private WorkshopCollection[] renderedSnapshots = [];

    internal static void OpenIgnored(CollectionProfile profile)
    {
        if (!Find.WindowStack.IsOpen(typeof(CollectionChangesDialog)))
            Find.WindowStack.Add(new CollectionChangesDialog(profile, 0, openIgnored: true));
    }

    private const float RowHeight = 48;
    private const int DiffSquareCount = 5;
    private static readonly Color AddedDiffColor = new(0.34f, 0.79f, 0.42f);
    private static readonly Color RemovedDiffColor = new(0.97f, 0.32f, 0.29f);
    private static readonly Color EmptyDiffColor = new(0.30f, 0.30f, 0.30f);
    private ulong selected = initiallySelected;
    private Vector2 collectionScroll;
    private Vector2 modScroll;
    private readonly HashSet<ulong> excludedAdditions = new();
    private readonly HashSet<ReviewDelta> selectedRemovals = new();
    private readonly record struct RowState(bool Eligible, string Status);

    private readonly List<ReviewMod> eligible = new();
    private readonly Dictionary<ulong, RowState> states = new();
    private readonly List<(ulong Id, string Title, string Added, string Removed, int AddedSquares, int RemovedSquares)> collections = new();
    private int subscriptionCount;
    private int unsubscriptionCount;
    private long installedVersion = -1;
    private bool eligibilityRefreshRequired;
    private long refreshAt;
    private bool steamOnline;
    private readonly List<(string Heading, ReviewMod Mod, ulong IgnoredId)> rows = new();
    private int renderedVersion = -1;
    private string feedback;
    private ReviewMod undoIgnore;

    public override Vector2 InitialSize => new(Math.Min(940, UI.screenWidth - 24), Math.Min(650, UI.screenHeight - 24));

    public override void PreOpen()
    {
        doCloseX = true;
        closeOnAccept = false;
        absorbInputAroundWindow = true;
        grayOutIfOtherDialogOpen = true;
        base.PreOpen();
    }

    public override void DoWindowContents(Rect rect)
    {
        reviewRefreshedThisFrame = false;
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 30, 32), managingIgnored ? "Manage ignored mods" : "Collection Changes");
        Text.Font = GameFont.Small;
        var online = CollectionsIntegration.SteamOnline;
        DrawLabel(new Rect(0, 34, rect.width, 22), online
            ? "Changes manage Steam subscriptions, not enabled mods or load order."
            : "Steam is offline. You can still review and ignore changes.");
        DrawLabel(new Rect(0, 56, rect.width, 22), "Bulk Workshop requests run only on the title screen and pause while a save is loaded.");

        if (selected != 0 && profile.Change(selected) == null)
            Select(0, managingIgnored);

        RefreshRows();
        var top = 84f;
        if (profile.IgnoreLoadError is { } error)
        {
            var height = Text.CalcHeight(error, rect.width);
            Widgets.Label(new Rect(0, top, rect.width, height), error);
            top += height + 5;
        }

        var leftWidth = Math.Min(230, rect.width * 0.30f);
        var bodyHeight = Math.Max(0, rect.height - top - 78);
        Widgets.DrawLineVertical(leftWidth + 8, top, bodyHeight);
        DrawCollections(new Rect(0, top, leftWidth, bodyHeight));
        RefreshRows();
        RefreshEligibility(online);
        DrawReview(new Rect(leftWidth + 17, top, rect.width - leftWidth - 17, bodyHeight));
        if (renderedVersion != profile.ReviewVersion)
        {
            RefreshRows();
            RefreshEligibility(online);
        }

        DrawFooter(rect);
        Text.Font = oldFont;
    }

    private void RefreshRows()
    {
        if (renderedVersion == profile.ReviewVersion)
            return;

        renderedVersion = profile.ReviewVersion;
        reviewRefreshedThisFrame = true;
        eligibilityRefreshRequired = true;
        renderedSnapshots = managingIgnored ? [] : selected == 0
            ? profile.Changes.Values.Select(change => change.After).ToArray()
            : profile.Change(selected) is { } selectedChange ? [selectedChange.After] : [];
        collections.Clear();
        collections.Add((0, $"All updated ({profile.Changes.Count})", null, null, 0, 0));

        foreach (var (id, updated) in profile.Changes)
        {
            var (addedSquares, removedSquares) = DiffSquares(updated.Added, updated.Removed);
            collections.Add((id, updated.After.Title, $"+{updated.Added}", $"-{updated.Removed}", addedSquares, removedSquares));
        }

        rows.Clear();
        if (managingIgnored)
        {
            BuildIgnoredRows();

            return;
        }

        var groups = profile.ReviewMods(selected).ToLookup(mod => mod.Deltas[0].CollectionId);

        foreach (var (id, change) in profile.Changes)
        {
            if (selected != 0 && id != selected)
                continue;

            rows.Add((change.Details.Length == 0 ? change.After.Title : $"{change.After.Title} · {change.Details}", null, 0));

            foreach (var mod in groups[id])
                rows.Add((null, mod, 0));

            if (selected != 0 && !groups.Contains(id) && change.Mods.Count != 0)
                rows.Add(("No mod changes left in this view.", null, 0));
        }

        if (rows.Count == 0)
            rows.Add(("No collection changes to review.", null, 0));
    }

    private void BuildIgnoredRows()
    {
        rows.Add(("Ignored changes · this session", null, 0));
        var dismissed = profile.ReviewMods(dismissed: true).ToArray();
        if (dismissed.Length == 0)
            rows.Add(("No ignored changes.", null, 0));
        else
        {
            var sourceNames = new Dictionary<ulong, string>();

            string SourceName(ulong collectionId)
            {
                if (!sourceNames.TryGetValue(collectionId, out var name))
                {
                    name = profile.Change(collectionId)?.After.Title;
                    sourceNames.Add(collectionId, string.IsNullOrWhiteSpace(name) ? "Unknown collection" : name);
                }

                return sourceNames[collectionId];
            }

            var groups = new Dictionary<ulong, List<ReviewMod>>();

            foreach (var mod in dismissed)
                foreach (var source in mod.Deltas.GroupBy(delta => delta.CollectionId))
                {
                    if (!groups.TryGetValue(source.Key, out var mods))
                        groups.Add(source.Key, mods = new());

                    mods.Add(mod with { Deltas = source.ToArray() });
                }

            foreach (var (sourceId, mods) in groups.OrderBy(group => SourceName(group.Key), StringComparer.Ordinal).ThenBy(group => group.Key))
            {
                rows.Add(($"From {SourceName(sourceId)} ({sourceId})", null, 0));

                foreach (var mod in mods)
                    rows.Add((null, mod, 0));
            }
        }

        rows.Add(("Always ignored additions", null, 0));
        var ignored = profile.IgnoredEntries().ToArray();
        if (ignored.Length == 0)
            rows.Add(("No mods are always ignored.", null, 0));
        else
            foreach (var group in ignored.GroupBy(entry => entry.Source, StringComparer.Ordinal))
            {
                rows.Add(($"Source: {group.Key ?? "Unknown source"}", null, 0));

                foreach (var entry in group)
                    rows.Add((string.IsNullOrWhiteSpace(entry.Title) ? $"Workshop item {entry.Id}" : entry.Title, null, entry.Id));
            }
    }

    private void DrawCollections(Rect pane)
    {
        Widgets.Label(new Rect(pane.x, pane.y, pane.width, 24), "Collections");
        var list = new Rect(pane.x, pane.y + 26, pane.width, Math.Max(0, pane.height - 26));
        var content = ScrollContents(list, collections.Count, ref collectionScroll);
        Widgets.BeginScrollView(list, ref collectionScroll, content, showScrollbars: true);
        var (first, last) = VisibleRows(list, collectionScroll, collections.Count);

        for (var i = first; i < last; i++)
        {
            var (id, title, added, removed, addedSquares, removedSquares) = collections[i];
            var row = new Rect(0, i * RowHeight, content.width, RowHeight);
            CollectionWidgets.DrawBackground(row, i);
            DrawCollectionChoice(row, id, title, added, removed, addedSquares, removedSquares);
        }

        Widgets.EndScrollView();
    }

    private void DrawCollectionChoice(Rect row, ulong id, string label, string added, string removed, int addedSquares, int removedSquares)
    {
        if (!managingIgnored && selected == id)
            Widgets.DrawHighlightSelected(row);

        DrawLabel(new Rect(5, row.y + 1, row.width - 10, 23), label);
        if (added != null)
            DrawDiff(row.x + 5, row.y + 25, added, removed, addedSquares, removedSquares);

        WorkshopMenuOptions.OpenOnRightClick(row, id);
        if (Widgets.ButtonInvisible(row))
            Select(id);
    }

    private static void DrawDiff(float x, float y, string added, string removed, int addedSquares, int removedSquares)
    {
        var previousColor = GUI.color;
        var addedWidth = Text.CalcSize(added).x;
        var removedWidth = Text.CalcSize(removed).x;
        GUI.color = previousColor * AddedDiffColor;
        Widgets.Label(new Rect(x, y, addedWidth + 1, 20), added);
        x += addedWidth + 7;
        GUI.color = previousColor * RemovedDiffColor;
        Widgets.Label(new Rect(x, y, removedWidth + 1, 20), removed);
        GUI.color = previousColor;
        x += removedWidth + 8;

        for (var i = 0; i < DiffSquareCount; i++)
        {
            var color = i < addedSquares ? AddedDiffColor
                : i < addedSquares + removedSquares ? RemovedDiffColor : EmptyDiffColor;
            Widgets.DrawBoxSolid(new Rect(x + i * 9, y + 5, 7, 7), color);
        }
    }

    private static (int Added, int Removed) DiffSquares(int added, int removed)
    {
        var total = (long)added + removed;
        if (total <= DiffSquareCount)
            return (added, removed);

        if (added == 0 || removed == 0)
            return added == 0 ? (0, DiffSquareCount) : (DiffSquareCount, 0);

        var addedSquares = Math.Clamp((int)Math.Round(added * (double)DiffSquareCount / total), 1, DiffSquareCount - 1);

        return (addedSquares, DiffSquareCount - addedSquares);
    }

    private void DrawReview(Rect pane)
    {
        if (managingIgnored)
            DrawLabel(new Rect(pane.x, pane.y, pane.width, 26), "Ignored changes and mods");
        else
        {
            var all = selected == 0;
            var scope = all ? $"All updated ({renderedSnapshots.Length})" : profile.Change(selected)?.After.Title ?? "Selected collection";
            var mark = new Rect(pane.xMax - 148, pane.y, 148, 26);
            DrawLabel(new Rect(pane.x, pane.y, Math.Max(0, pane.width - 156), 26), $"Review scope: {scope}");
            if (Widgets.ButtonText(mark, all ? "Mark all reviewed" : "Mark reviewed",
                active: renderedSnapshots.Length != 0 && !reviewRefreshedThisFrame))
                MarkReviewed();

            TooltipHandler.TipRegion(mark, reviewRefreshedThisFrame
                ? "The review changed. Read the updated list before acknowledging it."
                : "Acknowledging this review does not change Steam subscriptions, enabled mods, or load order.");
        }

        var controlsY = pane.y + 32;
        if (!managingIgnored)
        {
            if (Widgets.ButtonText(new Rect(pane.x, controlsY, 133, 26), "Select all eligible", active: eligible.Count != 0))
                SetAll(true);

            if (Widgets.ButtonText(new Rect(pane.x + 139, controlsY, 108, 26), "Clear selection", active: SelectedCount != 0))
                SetAll(false);
        }

        var listTop = managingIgnored ? 32 : 62;
        var list = new Rect(pane.x, pane.y + listTop, pane.width, Math.Max(0, pane.height - listTop));
        var content = ScrollContents(list, rows.Count, ref modScroll);
        Widgets.BeginScrollView(list, ref modScroll, content, showScrollbars: true);
        var (first, last) = VisibleRows(list, modScroll, rows.Count);

        for (var i = first; i < last; i++)
        {
            var row = new Rect(0, i * RowHeight, content.width, RowHeight);
            var (heading, mod, ignoredId) = rows[i];
            if (mod != null || ignoredId != 0)
                CollectionWidgets.DrawBackground(row, i);

            if (mod != null)
                DrawMod(row, mod);
            else
            {
                DrawLabel(new Rect(3, row.y + 10, row.width - (ignoredId == 0 ? 6 : 102), 26), heading);
                WorkshopMenuOptions.OpenOnRightClick(row, ignoredId);
                if (ignoredId != 0 && Widgets.ButtonText(new Rect(row.xMax - 93, row.y + 10, 93, 27), "Unignore"))
                    UnignoreMod(ignoredId);
            }
        }

        Widgets.EndScrollView();
    }

    private int SelectedCount => subscriptionCount + unsubscriptionCount;

    private void RefreshEligibility(bool online)
    {
        var now = Environment.TickCount64;
        var installedIndexVersion = CollectionsIntegration.InstalledVersion;
        var urgent = eligibilityRefreshRequired || online != steamOnline || installedIndexVersion != installedVersion;
        if (!urgent && now < refreshAt)
            return;

        refreshAt = now + 500;
        steamOnline = online;
        installedVersion = installedIndexVersion;
        eligibilityRefreshRequired = false;
        states.Clear();
        eligible.Clear();
        subscriptionCount = unsubscriptionCount = 0;
        if (managingIgnored)
            return;

        foreach (var (_, mod, _) in rows)
        {
            if (mod == null)
                continue;

            var id = mod.Mod.Id;
            if (mod.Subscription is not { } subscribe)
            {
                var reason = mod.Deltas.Any(delta => delta.Change.Before == null) && profile.IsIgnored(id) ? "Always ignored"
                    : !mod.Mod.Available ? "Unavailable"
                    : mod.Protection is { } collection ? $"Kept; still in {collection}" : null;
                states[id] = new(false, reason);
                continue;
            }

            var block = CollectionsIntegration.SubscriptionBlock(profile, id, subscribe, online);
            var error = CollectionsIntegration.SubscriptionError(id);
            states[id] = new(block == null, error ?? block);
            if (block != null)
                continue;

            eligible.Add(mod);
            if (IsChosen(mod, subscribe))
                UpdateCount(subscribe, 1);
        }
    }

    private bool IsChosen(ReviewMod mod, bool subscribe) => subscribe ? !excludedAdditions.Contains(mod.Mod.Id)
        : mod.Deltas.Any(selectedRemovals.Contains);

    private void SetAll(bool chosen)
    {
        foreach (var mod in eligible)
            SetChosen(mod, mod.Subscription.Value, chosen);
    }

    private void SetChosen(ReviewMod mod, bool subscribe, bool chosen)
    {
        if (chosen == IsChosen(mod, subscribe))
            return;

        if (subscribe)
        {
            if (chosen) excludedAdditions.Remove(mod.Mod.Id); else excludedAdditions.Add(mod.Mod.Id);
        }
        else
            foreach (var delta in mod.Deltas)
            {
                if (chosen) selectedRemovals.Add(delta); else selectedRemovals.Remove(delta);
            }

        UpdateCount(subscribe, chosen ? 1 : -1);
    }

    private void UpdateCount(bool subscribe, int delta)
    {
        if (subscribe) subscriptionCount += delta; else unsubscriptionCount += delta;
    }

    private IEnumerable<ReviewMod> Chosen(bool subscribe) =>
        eligible.Where(mod => mod.Subscription == subscribe && IsChosen(mod, subscribe));

    private void DrawMod(Rect row, ReviewMod mod)
    {
        var id = mod.Mod.Id;
        WorkshopMenuOptions.OpenOnRightClick(row, id);
        var state = states.GetValueOrDefault(id);
        if (state.Eligible)
        {
            var subscribe = mod.Subscription.Value;
            var chosen = IsChosen(mod, subscribe);
            Widgets.Checkbox(2, row.y + 13, ref chosen, size: 18);
            SetChosen(mod, subscribe, chosen);
        }

        var status = state.Status == null ? mod.Summary : $"{mod.Summary} · {state.Status}";
        DrawLabel(new Rect(26, row.y + 1, row.width - 126, 22), mod.Mod.Title);
        var statusRect = new Rect(26, row.y + 23, row.width - 126, 22);
        CollectionWidgets.DrawStatus(statusRect, status);
        TooltipHandler.TipRegion(statusRect, status);
        var action = new Rect(row.xMax - 93, row.y + 10, 93, 27);
        if (Widgets.ButtonText(action, managingIgnored ? "Restore" : "Ignore"))
            IgnoreChange(mod, !managingIgnored);

        if (!managingIgnored)
            TooltipHandler.TipRegion(action, "Hide this mod’s changes in the current review scope. This does not change Steam subscriptions.");
    }

    private void DrawFooter(Rect rect)
    {
        var y = rect.yMax - 65;
        if (feedback != null)
            DrawLabel(new Rect(0, y, rect.width - 82, 26), feedback);

        if (undoIgnore is { } ignored && Widgets.ButtonText(new Rect(rect.width - 76, y, 76, 26), "Undo"))
            IgnoreChange(ignored, false);

        var buttonWidth = Math.Min(172, (rect.width - 24) / 4);
        var button = new Rect(0, y + 31, buttonWidth, 30);
        var managementLabel = managingIgnored && profile.Changes.Count == 0 ? "Close"
            : managingIgnored ? "Back to changes" : "Manage ignored mods";
        if (Widgets.ButtonText(button, managementLabel))
        {
            if (managingIgnored && profile.Changes.Count == 0)
                Close();
            else
                Select(selected, !managingIgnored);
        }

        if (!managingIgnored)
        {
            button.x = rect.width - 3 * buttonWidth - 12;
            if (CollectionWidgets.ActionButton(button, $"Subscribe to {subscriptionCount}", subscriptionCount > 0))
                Apply(Chosen(true), true);

            button.x += buttonWidth + 6;
            if (CollectionWidgets.ActionButton(button, $"Unsubscribe from {unsubscriptionCount}", unsubscriptionCount > 0))
                ConfirmUnsubscribe();
        }

        button.x = rect.width - buttonWidth;
        if (Widgets.ButtonText(button, "Close"))
            Close();
    }

    private void ConfirmUnsubscribe()
    {
        var scope = selected;
        var chosen = Chosen(false).ToArray();
        var confirmed = chosen.SelectMany(mod => mod.Deltas).ToHashSet();
        var names = string.Join("\n", chosen.Select(mod => $"• {mod.Mod.Title}"));
        Find.WindowStack.Add(new Dialog_MessageBox($"Unsubscribe from these Workshop mods?\n\n{names}\n\nRequests run only on the title screen and pause while a save is loaded.",
            "Unsubscribe", () => Apply(profile.ReviewMods(scope).Where(mod => mod.Subscription == false && mod.Deltas.Any(confirmed.Contains)), false),
            "Cancel", buttonADestructive: true)
        { closeOnAccept = false });
    }

    private void Apply(IEnumerable<ReviewMod> mods, bool subscribe)
    {
        var queued = 0;

        foreach (var mod in mods)
            if (CollectionsIntegration.QueueSubscription(mod.Mod.Id, subscribe, profile))
                queued++;

        feedback = queued == 0 ? "No Workshop requests queued. Check the mod rows for status."
            : $"Queued {queued} Workshop request(s). Check the mod rows for status.";
        undoIgnore = null;
    }

    private void MarkReviewed()
    {
        var scope = selected;
        var acknowledged = profile.ReviewMods(scope).Concat(profile.ReviewMods(scope, dismissed: true))
            .SelectMany(mod => mod.Deltas).ToHashSet();
        var affectedIds = acknowledged.Select(delta => delta.Change.Mod.Id).ToHashSet();
        if (!profile.MarkReviewed(renderedSnapshots, scope == 0, out var stale))
        {
            feedback = stale ? "Changes changed while you were reviewing. Check the updated list and click again."
                : "Could not save reviewed changes. Please try again.";
            if (stale)
                renderedVersion = -1;

            return;
        }

        selectedRemovals.RemoveWhere(acknowledged.Contains);
        var remainingIds = profile.Changes.Values.SelectMany(change => change.Mods).Select(change => change.Mod.Id).ToHashSet();

        foreach (var id in affectedIds)
            if (!remainingIds.Contains(id))
                excludedAdditions.Remove(id);

        if (undoIgnore is { } undo)
        {
            var remaining = undo.Deltas.Where(delta => !acknowledged.Contains(delta)).ToArray();
            undoIgnore = remaining.Length == 0 ? null : undo with { Deltas = remaining };
        }

        feedback = scope == 0 ? "Marked all displayed collections reviewed. Steam was not changed."
            : "Marked this collection reviewed. Steam was not changed.";
    }

    private void UnignoreMod(ulong id)
    {
        feedback = profile.SetIgnored(id, false) ? "Future additions will be shown." : "Could not save ignored mods.";
        undoIgnore = null;
    }

    private void IgnoreChange(ReviewMod mod, bool ignored)
    {
        profile.SetChangeIgnored(mod, ignored);
        undoIgnore = ignored ? mod : null;
        feedback = ignored ? $"Ignored this change: {mod.Mod.Title}" : $"Restored change: {mod.Mod.Title}";
    }

    private void Select(ulong id, bool showIgnored = false)
    {
        if (selected == id && managingIgnored == showIgnored)
            return;

        selected = id;
        managingIgnored = showIgnored;
        renderedVersion = -1;
        modScroll = default;
    }

    private static void DrawLabel(Rect rect, string label)
    {
        Widgets.Label(rect, label.Truncate(rect.width));
        TooltipHandler.TipRegion(rect, label);
    }

    private static (int First, int Last) VisibleRows(Rect list, Vector2 scroll, int count) =>
        (Math.Max(0, (int)MathF.Floor(scroll.y / RowHeight)),
         Math.Min(count, (int)MathF.Ceiling((scroll.y + list.height) / RowHeight)));

    private static Rect ScrollContents(Rect list, int count, ref Vector2 scroll)
    {
        var height = count * RowHeight;
        scroll.y = Math.Clamp(scroll.y, 0, Math.Max(0, height - list.height));

        return new Rect(0, 0, list.width - 16, height);
    }
}
