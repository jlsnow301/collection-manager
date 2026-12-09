using UnityEngine;
using Verse;

namespace Collections;

internal static class CollectionWidgets
{
    internal static void DrawBackground(Rect row, int index)
    {
        if ((index & 1) != 0)
            Widgets.DrawAltRect(row);

        Widgets.DrawHighlightIfMouseover(row);
    }

    internal static void DrawStatus(Rect rect, string status, Color? tint = null)
    {
        var previousColor = GUI.color;
        GUI.color = previousColor * (tint ?? Color.grey);
        Widgets.Label(rect, status.Truncate(rect.width));
        GUI.color = previousColor;
    }

    internal static bool ActionButton(Rect rect, string label, bool enabled)
    {
        if (enabled)
            return Widgets.ButtonText(rect, label);

        var previousColor = GUI.color;
        GUI.color = previousColor * new Color(0.55f, 0.55f, 0.55f);
        Widgets.ButtonText(rect, label, doMouseoverSound: false, active: false);
        GUI.color = previousColor;

        return false;
    }
}
