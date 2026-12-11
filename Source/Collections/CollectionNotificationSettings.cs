using Verse;

namespace Collections;

public sealed class CollectionNotificationSettings : ModSettings
{
    internal bool WelcomeTourShown;

    public override void ExposeData()
    {
        base.ExposeData();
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

    internal static bool WelcomeTourShown => settings?.WelcomeTourShown ?? true;

    internal static void MarkWelcomeTourShown()
    {
        settings.WelcomeTourShown = true;
        settings.Write();
    }
}
