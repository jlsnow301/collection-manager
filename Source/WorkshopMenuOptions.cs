using System.Collections.Generic;
using Verse;

namespace Collections;

internal static class WorkshopMenuOptions
{
    internal static List<FloatMenuOption> Create(ulong id) =>
    [
        new FloatMenuOption("Open in browser", () => CollectionsIntegration.ViewInBrowser(id)),
        new FloatMenuOption("Open in Steam", () => CollectionsIntegration.ViewInSteam(id))
    ];
}
