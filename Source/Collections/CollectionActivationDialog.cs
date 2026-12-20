using System;
using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionActivationDialog : Window
{
    private const float RowHeight = 28;
    private readonly List<(string Label, List<string> Items)> groups = [];
    private readonly HashSet<int> expanded = [];
    private readonly string heading;
    private readonly string explanation;
    private readonly CollectionActivation plan;
    private readonly Func<bool> apply;
    private Vector2 scroll;
    private bool stale;

    internal CollectionActivationDialog(WorkshopCollection collection, bool only, CollectionActivation plan, Func<bool> apply)
    {
        this.plan = plan;
        this.apply = apply;
        closeOnAccept = false;
        closeOnCancel = true;
        absorbInputAroundWindow = true;
        heading = (only ? "Enable only this collection: " : "Enable collection mods: ") + CollectionProvenance.InlineText(collection.Title);
        explanation = only ? "Disable other mods. Keep Core, active DLC, Harmony, Collection Manager and required dependencies. Skipped collection mods stay unchanged."
            : "Keep all enabled mods and add installed collection mods and their required dependencies.";
        Add("Cannot apply", plan.Blocked);
        Add("Enable", plan.Enable);
        Add("Disable", plan.Disable);
        Add("Already enabled in collection", plan.AlreadyEnabled);
        Add("Keep enabled outside selection", plan.Kept);
        Add("Skipped", plan.Skipped);
        if (plan.Blocked.Count != 0)
            expanded.Add(0);
    }

    private void Add(string label, List<string> items)
    {
        if (items.Count != 0)
            groups.Add(($"{label} ({items.Count})", items));
    }

    public override Vector2 InitialSize => new(Math.Min(680, UI.screenWidth - 24), Math.Min(490, UI.screenHeight - 24));

    public override void DoWindowContents(Rect rect)
    {
        var title = new Rect(0, 0, rect.width, 32);
        var font = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(title, heading.Truncate(rect.width));
        TooltipHandler.TipRegion(title, heading);
        Text.Font = GameFont.Small;
        var height = Text.CalcHeight(explanation, rect.width);
        Widgets.Label(new Rect(0, 36, rect.width, height), explanation);
        var top = 44 + height;
        DrawGroups(new Rect(0, top, rect.width, Math.Max(0, rect.height - top - 80)));
        var status = stale ? "The collection or mod list changed. Close and preview again."
            : plan.Blocked.Count != 0 ? "Resolve the issues above before applying."
            : !plan.CanApply ? "No changes needed."
            : "Review and save in Addons. Steam subscriptions won’t change.";
        Widgets.Label(new Rect(0, rect.yMax - 74, rect.width, 40), status);
        if (Widgets.ButtonText(new Rect(0, rect.yMax - 32, 120, 32), "Cancel"))
            Close();
        else if (CollectionWidgets.ActionButton(new Rect(rect.xMax - 160, rect.yMax - 32, 160, 32), "Apply changes", !stale && plan.CanApply))
        {
            stale = !apply();
            if (!stale)
                Close();
        }
        Text.Font = font;
    }

    private void DrawGroups(Rect rect)
    {
        var count = groups.Count;
        foreach (var index in expanded)
            count += groups[index].Items.Count;
        var width = rect.width - 18;
        scroll.y = Math.Clamp(scroll.y, 0, Math.Max(0, count * RowHeight - rect.height));
        Widgets.BeginScrollView(rect, ref scroll, new Rect(0, 0, width, count * RowHeight));
        var y = 0f;
        for (var i = 0; i < groups.Count; i++)
        {
            var (label, items) = groups[i];
            var open = expanded.Contains(i);
            if (Widgets.ButtonText(new Rect(0, y, width, RowHeight - 2), (open ? "− " : "+ ") + label))
            {
                if (open) expanded.Remove(i);
                else expanded.Add(i);
            }
            y += RowHeight;
            if (!open)
                continue;

            var first = Math.Max(0, (int)((scroll.y - y) / RowHeight));
            var end = Math.Min(items.Count, (int)Math.Ceiling((scroll.y + rect.height - y) / RowHeight));
            for (var j = first; j < end; j++)
            {
                var row = new Rect(12, y + j * RowHeight, width - 12, RowHeight);
                Widgets.Label(row, items[j].Truncate(row.width));
                TooltipHandler.TipRegion(row, items[j]);
            }
            y += items.Count * RowHeight;
        }
        Widgets.EndScrollView();
    }
}
