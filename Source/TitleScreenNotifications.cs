using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal static class TitleScreenNotifications
{
    private static bool pending;

    internal static void QueueChangeNotification()
    {
        if (!Find.WindowStack.IsOpen(typeof(CollectionChangeNotification)))
            pending = true;
    }

    internal static void DrawOnMainMenu()
    {
        if (!pending || Find.UIRoot is not UIRoot_Entry)
            return;

        var profile = CollectionsIntegration.Profile;
        if (profile.Changes.Count == 0)
        {
            pending = false;
            return;
        }

        var mode = CollectionsMod.NotificationMode;
        if (mode == CollectionNotificationMode.Off)
        {
            pending = false;
            return;
        }

        if (Find.WindowStack.Count != 0)
            return;

        if (mode == CollectionNotificationMode.Popup)
        {
            pending = false;
            Find.WindowStack.Add(new CollectionChangeNotification(profile));
            return;
        }

        DrawLogNotification(profile);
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
        Widgets.Label(new Rect(panel.x + 10, panel.y + 7, panel.width - 20, 25), "Followed collections have changed.");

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

internal sealed class CollectionChangeNotification(CollectionProfile profile) : Window
{
    public override Vector2 InitialSize => new(440, 190);

    public override void PreOpen()
    {
        doCloseX = true;
        closeOnAccept = false;
        closeOnClickedOutside = true;
        absorbInputAroundWindow = true;
        grayOutIfOtherDialogOpen = true;
        base.PreOpen();
    }

    public override void DoWindowContents(Rect rect)
    {
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 28, 30), "Followed collection changes");
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(0, 38, rect.width, 58),
            "One or more followed collections have changed since your last review. View the changes now, or dismiss this notice. You can also review them from Collections.");

        var buttonY = rect.height - 38;
        if (Widgets.ButtonText(new Rect(rect.width - 184, buttonY, 88, 30), "View"))
        {
            Close();
            CollectionsIntegration.OpenChanges(profile);
        }
        if (Widgets.ButtonText(new Rect(rect.width - 88, buttonY, 88, 30), "Dismiss"))
            Close();
        Text.Font = oldFont;
    }
}
