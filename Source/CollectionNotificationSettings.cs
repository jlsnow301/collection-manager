using UnityEngine;
using Verse;

namespace Collections;

internal enum CollectionNotificationMode
{
    Popup,
    TitleScreenLog,
    Off
}

public sealed class CollectionNotificationSettings : ModSettings
{
    private int mode = (int)CollectionNotificationMode.Popup;

    internal CollectionNotificationMode Mode
    {
        get => mode is >= (int)CollectionNotificationMode.Popup and <= (int)CollectionNotificationMode.Off
            ? (CollectionNotificationMode)mode
            : CollectionNotificationMode.Popup;
        set => mode = (int)value;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref mode, "notificationMode", (int)CollectionNotificationMode.Popup);
    }
}

public sealed class CollectionsMod : Mod
{
    private static CollectionNotificationSettings settings;

    public CollectionsMod(ModContentPack content) : base(content)
    {
        settings = GetSettings<CollectionNotificationSettings>();
    }

    internal static CollectionNotificationMode NotificationMode => settings?.Mode ?? CollectionNotificationMode.Popup;

    public override string SettingsCategory() => "Collections";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 30), "Title-screen notifications");
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(inRect.x, inRect.y + 34, inRect.width, 38),
            "Choose how followed collection changes are announced. Changes remain available in Collections when notifications are off.");

        var width = inRect.width;
        if (Widgets.RadioButtonLabeled(new Rect(inRect.x, inRect.y + 80, width, 30), "Popup with View and Dismiss", settings.Mode == CollectionNotificationMode.Popup))
            settings.Mode = CollectionNotificationMode.Popup;
        if (Widgets.RadioButtonLabeled(new Rect(inRect.x, inRect.y + 116, width, 30), "Top-left title-screen text with View and Dismiss", settings.Mode == CollectionNotificationMode.TitleScreenLog))
            settings.Mode = CollectionNotificationMode.TitleScreenLog;
        if (Widgets.RadioButtonLabeled(new Rect(inRect.x, inRect.y + 152, width, 30), "Off", settings.Mode == CollectionNotificationMode.Off))
            settings.Mode = CollectionNotificationMode.Off;
        Text.Font = oldFont;
    }
}
