using System.Collections.Generic;
using UnityEngine;
using Verse;

namespace Collections;

internal static class WorkshopMenuOptions
{
    internal static bool ConsumeContextClick(Rect row, ulong id)
    {
        if (id == 0 || Event.current is not { type: EventType.MouseUp, button: 1 } || !Mouse.IsOver(row))
            return false;

        Event.current.Use();

        return true;
    }

    internal static void OpenOnRightClick(Rect row, ulong id)
    {
        if (ConsumeContextClick(row, id))
            Find.WindowStack.Add(new FloatMenu(Create(id)));
    }

    internal static List<FloatMenuOption> Create(ulong id) =>
    [
        new FloatMenuOption("Open in browser", () => CollectionsIntegration.ViewInBrowser(id)),
        new FloatMenuOption("Open in Steam", () => CollectionsIntegration.ViewInSteam(id))
    ];
}
