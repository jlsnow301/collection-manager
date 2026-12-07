using System;
using UnityEngine;
using Verse;

namespace Collections;

internal sealed class CollectionLookupDialog : Window
{
    private readonly CollectionProfile profile;
    private readonly Action<ulong> selectCollection;
    private string input = "";
    private string lastCheckedInput;
    private string message;
    private long autoCheckAt;
    private ulong checkingId;

    internal CollectionLookupDialog(CollectionProfile profile, Action<ulong> selectCollection)
    {
        this.profile = profile;
        this.selectCollection = selectCollection;
        doCloseX = true;
        closeOnAccept = false;
        absorbInputAroundWindow = true;
    }

    public override Vector2 InitialSize => new(Math.Min(480, UI.screenWidth - 24), 178);

    public override void DoWindowContents(Rect rect)
    {
        if (UpdateLookup())
            return;

        var oldFont = Text.Font;
        Text.Font = GameFont.Medium;
        Widgets.Label(new Rect(0, 0, rect.width - 30, 34), "Add collection");
        Text.Font = GameFont.Small;
        Widgets.Label(new Rect(0, 38, rect.width, 24), "Steam collection URL or ID");
        var nextInput = Widgets.TextField(new Rect(0, 63, rect.width - 76, 29), input, 512);
        if (nextInput != input)
        {
            input = nextInput;
            lastCheckedInput = null;
            message = null;
            autoCheckAt = Environment.TickCount64 + 450;
        }

        var check = Widgets.ButtonText(new Rect(rect.width - 70, 63, 70, 29), "Check", active: checkingId == 0);
        if (checkingId == 0)
        {
            var autoCheck = lastCheckedInput != input && Environment.TickCount64 >= autoCheckAt &&
                input.Contains("://", StringComparison.Ordinal);
            if (check || autoCheck)
            {
                if (WorkshopCollections.TryParseId(input, out var id))
                    Check(id);
                else if (check)
                    message = "Enter a Steam Workshop collection URL or ID.";
            }
        }

        if ((profile.Progress(checkingId) ?? message) is { } status)
            Widgets.Label(new Rect(0, 98, rect.width, rect.height - 98), status);
        Text.Font = oldFont;
    }

    private bool UpdateLookup()
    {
        if (checkingId == 0 || profile.IsChecking(checkingId))
            return false;

        var id = checkingId;
        checkingId = 0;
        if (input != lastCheckedInput)
            return false;

        message = profile.Error(id);
        if (message != null)
            return false;

        ShowResult(id);
        return true;
    }

    private void Check(ulong id)
    {
        lastCheckedInput = input;
        message = null;
        if (profile.Get(id) != null)
        {
            selectCollection(id);
            message = "You already follow this collection.";
        }
        else if (profile.GetUnfollowed(id) != null)
        {
            ShowResult(id);
        }
        else
        {
            checkingId = id;
            profile.Check(id);
        }
    }

    private void ShowResult(ulong id)
    {
        selectCollection(id);
        Close();
    }
}
