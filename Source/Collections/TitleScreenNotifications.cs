using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal static class TitleScreenNotifications
{
    private static bool pending;
    private static bool changesButtonHovered;

    internal static void QueueChangeNotification() => pending = true;

    [HarmonyPatch(typeof(MainMenuDrawer), nameof(MainMenuDrawer.DoMainMenuControls), typeof(Rect), typeof(bool))]
    private static class MainMenuModsOption
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var drawListing = AccessTools.Method(typeof(OptionListingUtility), nameof(OptionListingUtility.DrawOptionListing));
            var drawMainOptions = AccessTools.DeclaredMethod(typeof(TitleScreenNotifications), nameof(DrawMainOptions));
            var replaced = false;

            foreach (var instruction in instructions)
            {
                if (!replaced && instruction.Calls(drawListing))
                {
                    instruction.operand = drawMainOptions;
                    replaced = true;
                }

                yield return instruction;
            }
        }
    }

    private static float DrawMainOptions(Rect rect, List<ListableOption> options)
    {
        if (Find.UIRoot is UIRoot_Entry && CanDrawNotice(Find.WindowStack)
            && CollectionsMod.NotificationMode == CollectionNotificationMode.ModsButton
            && CollectionsIntegration.Profile is { } profile && profile.Changes.Count != 0)
        {
            string modsLabel = "Mods".Translate();

            for (var i = 0; i < options.Count; i++)
            {
                if (options[i].label != modsLabel)
                    continue;

                options[i] = new ModsOptionWithChanges(options[i], profile);
                break;
            }
        }

        return OptionListingUtility.DrawOptionListing(rect, options);
    }

    internal static void DrawOnMainMenu()
    {
        var showTooltip = changesButtonHovered;
        changesButtonHovered = false;
        if (showTooltip)
            DrawChangesTooltip();

        if (!pending || Find.UIRoot is not UIRoot_Entry)
            return;

        var profile = CollectionsIntegration.Profile;
        if (profile.Changes.Count == 0 || CollectionsMod.NotificationMode != CollectionNotificationMode.TitleScreenLog)
        {
            pending = false;

            return;
        }

        if (CanDrawNotice(Find.WindowStack))
            DrawLogNotification(profile);
    }

    private static bool CanDrawNotice(WindowStack windows)
    {
        for (var i = 0; i < windows.Count; i++)
        {
            var window = windows[i];
            if (window is not ImmediateWindow || window.absorbInputAroundWindow)
                return false;
        }

        return true;
    }

    private sealed class ModsOptionWithChanges(ListableOption mods, CollectionProfile profile) : ListableOption(mods.label, mods.action)
    {
        public override float DrawOption(Vector2 pos, float width)
        {
            const float buttonWidth = 32;
            const float gap = 4;
            var modsWidth = width - buttonWidth - gap;
            var height = mods.DrawOption(pos, modsWidth);
            var button = new Rect(pos.x + modsWidth + gap, pos.y, buttonWidth, height);
            if (Widgets.ButtonText(button, "!", drawBackground: true, doMouseoverSound: true, textColor: Color.yellow))
                CollectionsIntegration.OpenChanges(profile);

            changesButtonHovered = Event.current.type == EventType.Repaint && button.Contains(Event.current.mousePosition);

            return height;
        }
    }

    private static void DrawChangesTooltip()
    {
        const string label = "Collection Changes\nReview updates to collections you follow.";
        const float width = 270f;
        var previousFont = Text.Font;
        Text.Font = GameFont.Small;
        var height = Text.CalcHeight(label, width - 16f) + 12f;
        var position = GenUI.GetMouseAttachedWindowPos(width, height);
        var rect = new Rect(position.x, position.y, width, height);
        Widgets.DrawWindowBackground(rect);
        Widgets.Label(new Rect(rect.x + 8f, rect.y + 6f, width - 16f, height - 12f), label);
        Text.Font = previousFont;
    }

    private static void DrawLogNotification(CollectionProfile profile)
    {
        var width = Math.Min(380f, UI.screenWidth - 32f);
        if (width <= 0)
            return;

        var panel = new Rect(16, 148, width, 68);
        Widgets.DrawBoxSolid(panel, new Color(0.06f, 0.06f, 0.06f, 0.88f));
        var oldFont = Text.Font;
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(panel.x + 10, panel.y + 7, panel.width - 20, 25), "Collection Changes");

        if (Widgets.ButtonText(new Rect(panel.x + 10, panel.y + 34, 84, 26), "View"))
        {
            pending = false;
            CollectionsIntegration.OpenChanges(profile);
        }

        if (Widgets.ButtonText(new Rect(panel.x + 100, panel.y + 34, 84, 26), "Dismiss"))
            pending = false;

        Text.Font = oldFont;
    }
}
