using System;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionWelcomeTour : Window
{
    private static readonly Color Accent = new(1f, 0.79f, 0.38f);
    private static readonly (string Title, string Description)[] Steps =
    [
        ("Add a collection", "Click Collections. Use a Steam Workshop URL or ID to follow a collection and get updates."),
        ("Review changes", "When a collection you follow changes, you’ll get a notification! Review what changed and choose which mods to add or remove."),
        ("Ignore mods", "Want to cherry-pick? Ignore mods from a collection, or unignore them from the same menu.")
    ];

    private int step;

    internal CollectionWelcomeTour(Page_ModsConfig modsPage)
    {
        ModsPage = modsPage;
        closeOnAccept = false;
        absorbInputAroundWindow = true;
    }

    internal Page_ModsConfig ModsPage { get; }

    public override Vector2 InitialSize => new(Math.Min(520, UI.screenWidth - 24), 224);

    internal static void Highlight(Rect rect)
    {
        var oldColor = GUI.color;
        GUI.color = Accent;
        Widgets.DrawBox(rect, 2);
        GUI.color = oldColor;
    }

    public override void DoWindowContents(Rect rect)
    {
        var oldFont = Text.Font;
        var oldColor = GUI.color;
        var (title, description) = Steps[step];

        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width, 34), "Welcome to Collection Manager!");
        Text.Font = GameFont.Small;
        GUI.color = Accent;
        Widgets.Label(new Rect(0, 40, rect.width, 26), $"{step + 1} / {Steps.Length}   ·   {title}");
        GUI.color = oldColor;
        Widgets.Label(new Rect(0, 70, rect.width, 88), description);

        var buttonY = rect.height - 30;
        if (Widgets.ButtonText(new Rect(0, buttonY, 92, 30), "Skip tour"))
        {
            Close();
        }
        else
        {
            var hasNext = step + 1 < Steps.Length;
            if (Widgets.ButtonText(new Rect(rect.width - 244, buttonY, 86, 30), "Back", active: step > 0))
                step--;
            else if (Widgets.ButtonText(new Rect(rect.width - 150, buttonY, 150, 30), hasNext ? "Next" : "Open Collections"))
            {
                if (hasNext)
                    step++;
                else
                {
                    Close();
                    Find.WindowStack.Add(new CollectionsPage(ModsPage));
                }
            }
        }

        Text.Font = oldFont;
    }
}
