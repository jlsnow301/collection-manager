using UnityEngine;
using Verse;

namespace Collections;

internal enum CollectionNotificationMode
{
    ModsButton,
    TitleScreenLog,
    Off
}

public sealed class CollectionNotificationSettings : ModSettings
{
    private int mode = (int)CollectionNotificationMode.ModsButton;
    internal bool WelcomeTourShown;

    internal CollectionNotificationMode Mode
    {
        get => mode is >= (int)CollectionNotificationMode.ModsButton and <= (int)CollectionNotificationMode.Off
            ? (CollectionNotificationMode)mode
            : CollectionNotificationMode.ModsButton;
        set => mode = (int)value;
    }

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref mode, "notificationMode", (int)CollectionNotificationMode.ModsButton);
        Scribe_Values.Look(ref WelcomeTourShown, "welcomeTourShown");
    }
}

public sealed class CollectionsMod : Mod
{
    private static CollectionNotificationSettings settings;

    public CollectionsMod(ModContentPack content) : base(content)
    {
        settings = GetSettings<CollectionNotificationSettings>();
    }

    internal static CollectionNotificationMode NotificationMode => settings?.Mode ?? CollectionNotificationMode.ModsButton;
    internal static bool WelcomeTourShown => settings?.WelcomeTourShown ?? true;

    internal static void MarkWelcomeTourShown()
    {
        settings.WelcomeTourShown = true;
        settings.Write();
    }

    public override string SettingsCategory() => "Collections";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(inRect.x, inRect.y, inRect.width, 30), "Title-screen notifications");
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(inRect.x, inRect.y + 34, inRect.width, 38),
            "Choose how Collection Changes are shown. You can still review them in Collections when notifications are off.");

        var width = inRect.width;
        if (Widgets.RadioButtonLabeled(new Rect(inRect.x, inRect.y + 80, width, 30), "! next to Mods", settings.Mode == CollectionNotificationMode.ModsButton))
            settings.Mode = CollectionNotificationMode.ModsButton;

        if (Widgets.RadioButtonLabeled(new Rect(inRect.x, inRect.y + 116, width, 30), "Top-left title-screen text with View and Dismiss", settings.Mode == CollectionNotificationMode.TitleScreenLog))
            settings.Mode = CollectionNotificationMode.TitleScreenLog;

        if (Widgets.RadioButtonLabeled(new Rect(inRect.x, inRect.y + 152, width, 30), "Off", settings.Mode == CollectionNotificationMode.Off))
            settings.Mode = CollectionNotificationMode.Off;

        Text.Font = oldFont;
    }
}
