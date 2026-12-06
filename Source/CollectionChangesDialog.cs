using System;
using System.Linq;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionChangesDialog(CollectionProfile profile, ulong initiallySelected) : Window
{
    private static readonly Color AddedColor = new(0.42f, 0.78f, 0.46f);
    private static readonly Color RemovedColor = new(0.95f, 0.46f, 0.46f);
    private static readonly Color EmptyColor = new(0.29f, 0.31f, 0.33f);
    private const float CollectionRowHeight = 53;
    private const float ModRowHeight = 50;
    private ulong selected = initiallySelected;
    private Vector2 collectionScroll;
    private Vector2 modScroll;
    private string feedback;

    public override Vector2 InitialSize => new(Math.Min(940, UI.screenWidth - 24), Math.Min(650, UI.screenHeight - 24));

    public override void PreOpen()
    {
        doCloseX = true;
        closeOnAccept = false;
        absorbInputAroundWindow = true;
        base.PreOpen();
    }

    public override void DoWindowContents(Rect rect)
    {
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 30, 34), "Followed collection changes");
        Text.Font = GameFont.Small;

        var changes = profile.Changes;
        if (changes.Count == 0)
        {
            Widgets.Label(new Rect(0, 42, rect.width, 26), "No changes to review.");
        }
        else
        {
            if (!changes.ContainsKey(selected))
                Select(changes.First().Key);
            var leftWidth = Math.Min(270, rect.width * 0.35f);
            const float top = 46;
            const float gap = 20;
            var height = rect.height - top - 78;
            Widgets.DrawLineVertical(leftWidth + gap / 2, top, height);
            DrawCollections(new Rect(0, top, leftWidth, height));
            DrawMods(new Rect(leftWidth + gap, top, rect.width - leftWidth - gap, height), changes[selected]);
            DrawFooter(rect);
        }

        Text.Font = oldFont;
    }

    private void DrawCollections(Rect pane)
    {
        Widgets.Label(new Rect(pane.x, pane.y, pane.width, 25), "Changed collections");
        var list = new Rect(pane.x, pane.y + 28, pane.width, pane.height - 28);
        var entries = profile.Changes;
        var content = ScrollContents(list, entries.Count, CollectionRowHeight, ref collectionScroll);
        Widgets.BeginScrollView(list, ref collectionScroll, content);
        var rowY = 0f;
        foreach (var (id, change) in entries)
        {
            var row = new Rect(0, rowY, content.width, CollectionRowHeight - 3);
            rowY += CollectionRowHeight;
            if (row.yMax < collectionScroll.y || row.y > collectionScroll.y + list.height)
                continue;
            if (id == selected)
                Widgets.DrawHighlightSelected(row);
            var title = new Rect(4, row.y + 2, row.width - 8, 24);
            Widgets.Label(title, change.After.Title.Truncate(title.width));
            DrawDiff(new Rect(4, row.y + 24, row.width - 8, 22), change);
            TooltipHandler.TipRegion(row, change.After.Title);
            if (Widgets.ButtonInvisible(row))
                Select(id);
        }
        Widgets.EndScrollView();
    }

    private void DrawMods(Rect pane, CollectionChange change)
    {
        var title = new Rect(pane.x, pane.y, pane.width, 25);
        Widgets.Label(title, change.After.Title.Truncate(title.width));
        TooltipHandler.TipRegion(title, change.After.Title);
        var y = pane.y + 27;
        if (change.Details is { Length: > 0 } details)
        {
            var detailRect = new Rect(pane.x, y, pane.width, 24);
            Widgets.Label(detailRect, details.Truncate(detailRect.width));
            TooltipHandler.TipRegion(detailRect, details);
            y += 25;
        }
        if (change.Mods.Count == 0)
        {
            Widgets.Label(new Rect(pane.x, y, pane.width, 26), "No individual mod changes.");
            return;
        }

        var list = new Rect(pane.x, y, pane.width, pane.yMax - y);
        var content = ScrollContents(list, change.Mods.Count, ModRowHeight, ref modScroll);
        Widgets.BeginScrollView(list, ref modScroll, content);
        var first = (int)(modScroll.y / ModRowHeight);
        var end = Math.Min(change.Mods.Count, (int)MathF.Ceiling((modScroll.y + list.height) / ModRowHeight));
        for (var i = first; i < end; i++)
            DrawMod(new Rect(0, i * ModRowHeight, content.width, ModRowHeight - 2), change.Mods[i]);
        Widgets.EndScrollView();
    }

    private static void DrawMod(Rect row, ModChange change)
    {
        var mod = change.Mod;
        var label = change.Before == null ? "Added" : change.After == null ? "Removed" : "Updated";
        var color = change.Before == null ? AddedColor : change.After == null ? RemovedColor : EmptyColor;
        Widgets.DrawBoxSolid(new Rect(row.x, row.y + 3, 3, row.height - 6), color);
        var title = new Rect(row.x + 9, row.y + 2, row.width - 130, 24);
        Widgets.Label(title, mod.Title.Truncate(title.width));
        var detail = change.After is { Available: false } ? $"{label} · Unavailable" : label;
        if (change.Before != null && change.After != null && change.Before.Title != change.After.Title)
            detail += $" · Previously: {change.Before.Title}";
        var action = new Rect(row.xMax - 116, row.y + 10, 116, 28);
        if (change.Subscription is { } subscribe)
        {
            var pending = CollectionsIntegration.PendingSubscription(mod.Id);
            var online = CollectionsIntegration.SteamOnline;
            var satisfied = online && CollectionsIntegration.IsSubscribed(mod.Id) == subscribe;
            var actionLabel = subscribe ? "Subscribe" : "Unsubscribe";
            if (Widgets.ButtonText(action, pending ?? (!online ? "Steam offline" : satisfied ? (subscribe ? "Subscribed" : "Not subscribed") : actionLabel),
                active: online && pending == null && !satisfied))
                CollectionsIntegration.SetSubscription(mod.Id, subscribe);
            if (!satisfied && CollectionsIntegration.SubscriptionError(mod.Id) is { } error)
                detail += $" · {error}";
        }
        var subtitle = new Rect(title.x, row.y + 24, title.width, 23);
        Widgets.Label(subtitle, detail.Truncate(subtitle.width));
        TooltipHandler.TipRegion(new Rect(title.x, row.y, title.width, row.height), $"{mod.Title}\n{detail}");
    }

    private void DrawFooter(Rect rect)
    {
        var y = rect.yMax - 68;
        var online = CollectionsIntegration.SteamOnline;
        var hint = online ? feedback ?? "Bulk actions skip ignored additions and mods still in followed collections." : "Steam is offline. Subscription changes are unavailable.";
        var hintRect = new Rect(0, y, rect.width, 28);
        Widgets.Label(hintRect, hint.Truncate(hintRect.width));
        TooltipHandler.TipRegion(hintRect, hint);
        var allWidth = Math.Min(235, rect.width / 2 - 5);
        var selectedWidth = Math.Min(204, rect.width / 2 - 5);
        if (Widgets.ButtonText(new Rect(0, y + 31, allWidth, 30), "Apply all collections", active: online))
            Apply(0);
        if (Widgets.ButtonText(new Rect(rect.width - selectedWidth, y + 31, selectedWidth, 30), "Apply this collection", active: online))
            Apply(selected);
    }

    private void Apply(ulong collectionId)
    {
        var queued = 0;
        foreach (var (id, subscribe) in profile.BulkSubscriptions(collectionId))
            if (CollectionsIntegration.SetSubscription(id, subscribe))
                queued++;
        feedback = queued == 0 ? "No eligible subscription requests started. Check the mod rows for status." : $"{queued} Steam request(s) started. Check the mod rows for status.";
    }

    private void Select(ulong id)
    {
        if (selected == id)
            return;
        selected = id;
        modScroll = default;
        feedback = null;
    }

    private static Rect ScrollContents(Rect list, int count, float rowHeight, ref Vector2 scroll)
    {
        var height = count * rowHeight;
        scroll.y = Math.Clamp(scroll.y, 0, Math.Max(0, height - list.height));
        return new Rect(0, 0, list.width - 16, height);
    }

    private static void DrawDiff(Rect row, CollectionChange change)
    {
        Widgets.Label(new Rect(row.x, row.y, row.width - 39, row.height), $"+{change.Added}  −{change.Removed}");
        const int blocks = 5;
        var total = change.Added + change.Removed;
        var filled = Math.Min(blocks, total);
        var added = total == 0 ? 0 : (int)MathF.Round(filled * (float)change.Added / total);
        if (change.Added > 0 && change.Removed > 0)
            added = Math.Clamp(added, 1, filled - 1);
        for (var i = 0; i < blocks; i++)
            Widgets.DrawBoxSolid(new Rect(row.xMax - 39 + 8 * i, row.y + 7, 6, 9),
                i < added ? AddedColor : i < filled ? RemovedColor : EmptyColor);
    }
}
