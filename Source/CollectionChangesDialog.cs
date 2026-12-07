using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionChangesDialog(CollectionProfile profile, ulong initiallySelected) : Window
{
    private const float RowHeight = 48;
    private ulong selected = initiallySelected;
    private Vector2 collectionScroll;
    private Vector2 modScroll;
    private readonly HashSet<ulong> excludedAdditions = new();
    private readonly HashSet<ReviewDelta> selectedRemovals = new();
    private readonly List<ReviewMod> subscriptions = new();
    private readonly List<ReviewMod> unsubscriptions = new();
    private readonly List<(string Heading, ReviewMod Mod, ulong IgnoredId)> rows = new();
    private int renderedVersion = -1;
    private bool managingIgnored;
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
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 30, 32), "Followed collection changes");
        Text.Font = GameFont.Small;
        DrawLabel(new Rect(0, 34, rect.width, 24), "Changes Steam Workshop subscriptions, not enabled mods or load order.");

        if (selected != 0 && profile.Change(selected) == null)
            Select(0, managingIgnored);
        var leftWidth = Math.Min(230, rect.width * 0.30f);
        var bodyHeight = Math.Max(0, rect.height - 140);
        Widgets.DrawLineVertical(leftWidth + 8, 62, bodyHeight);
        DrawCollections(new Rect(0, 62, leftWidth, bodyHeight));
        DrawReview(new Rect(leftWidth + 17, 62, rect.width - leftWidth - 17, bodyHeight));
        DrawFooter(rect);
        Text.Font = oldFont;
    }

    private void DrawCollections(Rect pane)
    {
        Widgets.Label(new Rect(pane.x, pane.y, pane.width, 24), "Collections");
        var list = new Rect(pane.x, pane.y + 26, pane.width, Math.Max(0, pane.height - 26));
        var content = ScrollContents(list, profile.Changes.Count + 1, ref collectionScroll);
        Widgets.BeginScrollView(list, ref collectionScroll, content);
        DrawCollectionChoice(new Rect(0, 0, content.width, RowHeight), 0, $"All updated ({profile.Changes.Count})", null);
        var y = RowHeight;
        foreach (var (id, change) in profile.Changes)
        {
            var row = new Rect(0, y, content.width, RowHeight);
            y += RowHeight;
            if (row.yMax >= collectionScroll.y && row.y <= collectionScroll.y + list.height)
                DrawCollectionChoice(row, id, change.After.Title, $"+{change.Added} added   −{change.Removed} removed");
        }
        Widgets.EndScrollView();
    }

    private void DrawCollectionChoice(Rect row, ulong id, string label, string summary)
    {
        if (!managingIgnored && selected == id)
            Widgets.DrawHighlightSelected(row);
        DrawLabel(new Rect(5, row.y + 1, row.width - 10, 23), label);
        if (summary != null)
            Widgets.Label(new Rect(5, row.y + 23, row.width - 10, 23), summary);
        if (Widgets.ButtonInvisible(row))
            Select(id);
    }

    private void DrawReview(Rect pane)
    {
        RefreshRows();
        subscriptions.Clear();
        unsubscriptions.Clear();
        var online = CollectionsIntegration.SteamOnline;
        var selectAll = !managingIgnored && Widgets.ButtonText(new Rect(pane.x, pane.y, 133, 26), "Select all eligible", active: online);
        var clear = !managingIgnored && Widgets.ButtonText(new Rect(pane.x + 139, pane.y, 108, 26), "Clear selection", active: online);
        if (managingIgnored)
            DrawLabel(new Rect(pane.x, pane.y, pane.width, 26), profile.IgnoreLoadError ?? "Ignored changes and mods");

        var list = new Rect(pane.x, pane.y + 32, pane.width, Math.Max(0, pane.height - 32));
        var content = ScrollContents(list, rows.Count, ref modScroll);
        Widgets.BeginScrollView(list, ref modScroll, content);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = new Rect(0, i * RowHeight, content.width, RowHeight);
            var visible = row.yMax >= modScroll.y && row.y <= modScroll.y + list.height;
            var (heading, mod, ignoredId) = rows[i];
            if (mod != null)
                DrawMod(row, mod, visible, online, selectAll, clear);
            else if (visible)
            {
                DrawLabel(new Rect(3, row.y + 10, row.width - (ignoredId == 0 ? 6 : 102), 26), heading);
                if (ignoredId != 0 && Widgets.ButtonText(new Rect(row.xMax - 93, row.y + 10, 93, 27), "Unignore"))
                    SetIgnoredMod(ignoredId, false);
            }
        }
        Widgets.EndScrollView();
    }

    private void RefreshRows()
    {
        if (renderedVersion == profile.ReviewVersion)
            return;
        renderedVersion = profile.ReviewVersion;
        rows.Clear();
        if (managingIgnored)
        {
            rows.Add(("Ignored changes · this session", null, 0));
            foreach (var mod in profile.ReviewMods(dismissed: true))
                rows.Add((null, mod, 0));
            if (rows.Count == 1)
                rows.Add(("No ignored changes.", null, 0));
            rows.Add(("Always ignored additions", null, 0));
            if (profile.IgnoredMods.Count == 0)
                rows.Add(("No mods are always ignored.", null, 0));
            foreach (var id in profile.IgnoredMods.Order())
                rows.Add((profile.FindReviewMod(id)?.Title ?? $"Workshop item {id}", null, id));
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

    private void DrawMod(Rect row, ReviewMod mod, bool visible, bool online, bool selectAll, bool clear)
    {
        var id = mod.Mod.Id;
        var pending = mod.Subscription.HasValue ? CollectionsIntegration.PendingSubscription(id) : null;
        var eligible = online && mod.Subscription is { } direction && pending == null && CollectionsIntegration.IsSubscribed(id) != direction;
        if (!visible && !eligible)
            return;
        if (eligible)
        {
            var subscribe = mod.Subscription.Value;
            var wasChosen = subscribe ? !excludedAdditions.Contains(id) : mod.Deltas.Any(selectedRemovals.Contains);
            var chosen = selectAll || !clear && wasChosen;
            if (visible)
                Widgets.Checkbox(2, row.y + 13, ref chosen, size: 18);
            if (chosen != wasChosen || clear)
            {
                if (subscribe)
                {
                    if (chosen) excludedAdditions.Remove(id); else excludedAdditions.Add(id);
                }
                else
                    foreach (var delta in mod.Deltas)
                    {
                        if (chosen) selectedRemovals.Add(delta); else selectedRemovals.Remove(delta);
                    }
            }
            if (chosen)
                (subscribe ? subscriptions : unsubscriptions).Add(mod);
        }
        if (!visible)
            return;

        var status = managingIgnored ? mod.Summary : RowStatus(mod, online, eligible, pending);
        DrawLabel(new Rect(26, row.y + 1, row.width - 126, 22), mod.Mod.Title);
        DrawLabel(new Rect(26, row.y + 23, row.width - 126, 22), status);
        if (!Widgets.ButtonText(new Rect(row.xMax - 93, row.y + 10, 93, 27), managingIgnored ? "Restore" : "Ignore…"))
            return;
        if (managingIgnored)
            IgnoreChange(mod, false);
        else
        {
            var options = new List<FloatMenuOption> { new("Ignore this change", () => IgnoreChange(mod, true)) };
            if (mod.Deltas.Any(delta => delta.Change.Before == null) && profile.IgnoreLoadError == null && !profile.IsIgnored(id))
                options.Add(new("Always ignore additions for this mod", () => SetIgnoredMod(id, true)));
            Find.WindowStack.Add(new FloatMenu(options));
        }
    }

    private string RowStatus(ReviewMod mod, bool online, bool eligible, string pending)
    {
        var status = mod.Subscription is { } subscribe
            ? pending ?? (!online ? "Steam offline" : eligible ? subscribe ? "Subscribe" : "Unsubscribe"
                : subscribe ? "Already subscribed" : "Already unsubscribed")
            : mod.Protection is { } collection ? $"Kept; still in {collection}"
            : mod.Deltas.Any(delta => delta.Change.Before == null) && profile.IsIgnored(mod.Mod.Id) ? "Always ignored"
            : !mod.Mod.Available ? "Unavailable" : null;
        if (eligible && CollectionsIntegration.SubscriptionError(mod.Mod.Id) is { } error)
            status = $"{status} failed: {error}";
        return status == null ? mod.Summary : $"{status} · {mod.Summary}";
    }

    private void DrawFooter(Rect rect)
    {
        var y = rect.yMax - 65;
        var hint = feedback ?? (!CollectionsIntegration.SteamOnline ? "Steam is offline. You can still ignore changes." : null);
        if (hint != null)
            DrawLabel(new Rect(0, y, rect.width - 82, 26), hint);
        if (undoIgnore is { } ignored && Widgets.ButtonText(new Rect(rect.width - 76, y, 76, 26), "Undo"))
            IgnoreChange(ignored, false);

        var buttonWidth = Math.Min(172, (rect.width - 24) / 4);
        var button = new Rect(0, y + 31, buttonWidth, 30);
        if (Widgets.ButtonText(button, managingIgnored ? "Back to changes" : "Manage ignored mods"))
            Select(selected, !managingIgnored);
        if (!managingIgnored)
        {
            button.x = rect.width - 3 * buttonWidth - 12;
            if (Widgets.ButtonText(button, $"Subscribe to {subscriptions.Count}", active: subscriptions.Count > 0))
                Apply(subscriptions, true);
            button.x += buttonWidth + 6;
            if (Widgets.ButtonText(button, $"Unsubscribe from {unsubscriptions.Count}…", active: unsubscriptions.Count > 0))
                ConfirmUnsubscribe();
        }
        button.x = rect.width - buttonWidth;
        if (Widgets.ButtonText(button, "Close"))
            Close();
    }

    private void ConfirmUnsubscribe()
    {
        var scope = selected;
        var confirmed = unsubscriptions.SelectMany(mod => mod.Deltas).ToHashSet();
        var names = string.Join("\n", unsubscriptions.Select(mod => $"• {mod.Mod.Title}"));
        Find.WindowStack.Add(new Dialog_MessageBox($"Unsubscribe from these Workshop mods?\n\n{names}",
            "Unsubscribe", () => Apply(profile.ReviewMods(scope).Where(mod => mod.Subscription == false && mod.Deltas.Any(confirmed.Contains)), false),
            "Cancel", buttonADestructive: true) { closeOnAccept = false });
    }

    private void Apply(IEnumerable<ReviewMod> mods, bool subscribe)
    {
        var queued = 0;
        foreach (var mod in mods)
            if (CollectionsIntegration.SetSubscription(mod.Mod.Id, subscribe))
                queued++;
        feedback = queued == 0 ? "No Workshop requests started. Check the mod rows for status."
            : $"Started {queued} Workshop request(s). Check the mod rows for status.";
        undoIgnore = null;
    }

    private void SetIgnoredMod(ulong id, bool ignored)
    {
        feedback = profile.SetIgnored(id, ignored) ? ignored ? "Future additions will be ignored." : "Future additions will be shown."
            : "Could not save ignored mods.";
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

    private static Rect ScrollContents(Rect list, int count, ref Vector2 scroll)
    {
        var height = count * RowHeight;
        scroll.y = Math.Clamp(scroll.y, 0, Math.Max(0, height - list.height));
        return new Rect(0, 0, list.width - 16, height);
    }
}
