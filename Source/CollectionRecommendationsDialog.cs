using System;
using System.Linq;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionRecommendationsDialog : Window
{
    private const float RowHeight = 32;
    private readonly Page_ModsConfig modsPage;
    private readonly CollectionProfile profile;
    private readonly ModCollectionManifest manifest;
    private readonly Action<ulong> select;
    private readonly AuthorCollection[] recommendations;
    private readonly bool[] chosen;
    private Vector2 scroll;
    private ulong[] pending;
    private int checkedCount;
    private ulong checkingId;
    private string status;

    internal CollectionRecommendationsDialog(Page_ModsConfig modsPage, CollectionProfile profile,
        ModCollectionManifest manifest, Action<ulong> select)
    {
        this.modsPage = modsPage;
        this.profile = profile;
        this.manifest = manifest;
        this.select = select;
        recommendations = manifest.Collections.Where(entry => entry.Recommend).ToArray();
        chosen = recommendations.Select(entry => profile.GetUnfollowed(entry.Id) == null).ToArray();
        doCloseX = true;
        closeOnAccept = false;
        absorbInputAroundWindow = true;
    }

    public override Vector2 InitialSize => new(Math.Min(610, UI.screenWidth - 24), Math.Min(476, UI.screenHeight - 24));

    public override void DoWindowContents(Rect rect)
    {
        UpdateFollow();
        if (!IsOpen)
            return;

        var previousFont = Text.Font;
        Text.Font = GameFont.Medium;
        var heading = new Rect(0, 0, rect.width - 30, 34);
        var title = $"Recommended by {manifest.SourceLabel}";
        Widgets.Label(heading, title.Truncate(heading.width));
        TooltipHandler.TipRegion(heading, title);
        Text.Font = GameFont.Small;
        const string explanation = "Following adds collections to your library. It does not subscribe to or enable mods.";
        var explanationHeight = Text.CalcHeight(explanation, rect.width);
        Widgets.Label(new Rect(0, 39, rect.width, explanationHeight), explanation);

        var footerY = rect.yMax - 34;
        var statusY = footerY - 48;
        var top = 47 + explanationHeight;
        var viewport = new Rect(0, top, rect.width, Math.Max(0, statusY - top));
        DrawRows(viewport, out var selected, out var newFollows);
        if (status != null)
            Widgets.Label(new Rect(0, statusY + 4, rect.width, 40), status);

        var buttonWidth = (rect.width - 8) / 2;
        if (Widgets.ButtonText(new Rect(0, footerY, buttonWidth, 32), $"Follow selected ({newFollows})",
            active: pending == null && newFollows != 0))
        {
            pending = SelectedIds(newOnly: true);
            checkedCount = 0;
            checkingId = 0;
        }
        if (Widgets.ButtonText(new Rect(buttonWidth + 8, footerY, buttonWidth, 32), "Preview append…",
            active: pending == null && selected != 0))
            Find.WindowStack.Add(new CollectionAppendDialog(modsPage, profile, SelectedIds(newOnly: false)));
        Text.Font = previousFont;
    }

    private void DrawRows(Rect viewport, out int selected, out int newFollows)
    {
        selected = newFollows = 0;
        var width = viewport.width - 16;
        Widgets.BeginScrollView(viewport, ref scroll, new Rect(0, 0, width, recommendations.Length * RowHeight));
        for (var index = 0; index < recommendations.Length; index++)
        {
            var entry = recommendations[index];
            var archived = profile.GetUnfollowed(entry.Id) != null;
            var followed = profile.Get(entry.Id);
            var y = index * RowHeight;
            Widgets.Checkbox(4, y + 6, ref chosen[index], size: 20, disabled: archived || pending != null);
            var label = CollectionProvenance.InlineText(followed?.Title ?? profile.Preview(entry.Id)?.Title ?? entry.Label ?? $"Collection {entry.Id}");
            if (archived)
                label += " · Previously unfollowed";
            else if (followed != null)
                label += " · Following";
            var row = new Rect(32, y + 4, width - 34, 24);
            Widgets.Label(row, label.Truncate(row.width));
            TooltipHandler.TipRegion(new Rect(0, y, width, RowHeight), $"Suggestion: referral from {manifest.SourceLabel}\n{label}");
            if (chosen[index] && !archived)
            {
                selected++;
                if (followed == null)
                    newFollows++;
            }
        }
        Widgets.EndScrollView();
    }

    private ulong[] SelectedIds(bool newOnly) => recommendations.Where((entry, index) => chosen[index] &&
        profile.GetUnfollowed(entry.Id) == null && (!newOnly || profile.Get(entry.Id) == null))
        .Select(entry => entry.Id).ToArray();

    private void UpdateFollow()
    {
        if (pending == null)
            return;
        while (checkedCount < pending.Length)
        {
            var id = pending[checkedCount];
            if (profile.Preview(id) != null || profile.Get(id) != null || profile.GetUnfollowed(id) != null)
            {
                checkedCount++;
                continue;
            }
            if (checkingId != id)
            {
                checkingId = id;
                if (!profile.IsChecking(id))
                    profile.Check(id);
            }
            else if (!profile.IsChecking(id) && profile.Error(id) is { } error)
            {
                status = $"Collection {id}: {error}";
                pending = null;
                return;
            }
            status = $"Checking {checkedCount + 1} of {pending.Length}… {profile.Progress(id)}";
            return;
        }

        var ids = pending;
        pending = null;
        if (!profile.FollowPreviews(ids))
        {
            status = "Could not save the selected collections. No collections were followed.";
            return;
        }
        select(ids[0]);
        Close();
    }
}
