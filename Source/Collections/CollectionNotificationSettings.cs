using UnityEngine;
using Verse;

namespace Collections;

public sealed class CollectionNotificationSettings : ModSettings
{
    internal bool WelcomeTourShown;
    internal bool DisableDuplicateManager = true;

    public override void ExposeData()
    {
        base.ExposeData();
        Scribe_Values.Look(ref WelcomeTourShown, "welcomeTourShown");
        Scribe_Values.Look(ref DisableDuplicateManager, "disableDuplicateTitleScreenCollectionManager", true);
    }
}

public sealed class CollectionsMod : Mod
{
    private static CollectionNotificationSettings settings;

    public CollectionsMod(ModContentPack content) : base(content)
    {
        settings = GetSettings<CollectionNotificationSettings>();
        if (settings.DisableDuplicateManager)
            DuplicateCollectionManager.Disable();
    }

    public override string SettingsCategory() => "Collection Manager";

    public override void DoSettingsWindowContents(Rect inRect)
    {
        var listing = new Listing_Standard();
        listing.Begin(inRect);
        listing.CheckboxLabeled("Disable duplicate title screen collection manager", ref settings.DisableDuplicateManager);
        listing.Label("Stops the extra title screen bar and its startup Workshop check. Restart RimWorld after changing this setting.");
        listing.End();
    }

    internal static bool WelcomeTourShown => settings?.WelcomeTourShown ?? true;

    internal static void MarkWelcomeTourShown()
    {
        settings.WelcomeTourShown = true;
        settings.Write();
    }
}
