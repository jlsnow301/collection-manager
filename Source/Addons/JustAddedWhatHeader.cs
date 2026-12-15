using System;
using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

internal static class JustAddedWhatHeader
{
    private static readonly AccessTools.FieldRef<bool> ShowButton;
    private static readonly Func<int> NewCount;
    private static readonly Action<Rect, List<ModMetaData>> DrawButton;

    static JustAddedWhatHeader()
    {
        var list = AccessTools.DeclaredMethod(typeof(Page_ModsConfig), "DoModList");
        foreach (var prefix in Harmony.GetPatchInfo(list).Prefixes)
        {
            var method = prefix.PatchMethod;
            if (method.DeclaringType?.FullName != "JustAddedWhat.Patch_Page_ModsConfig" || method.Name != "DoModList_Prefix")
                continue;

            var assembly = method.DeclaringType.Assembly;
            var setting = assembly.GetType("JustAddedWhat.JawSettings")?.GetField("showReadButton");
            var count = assembly.GetType("JustAddedWhat.NewModTracker")?.GetProperty("NewCount")?.GetMethod;
            if (setting is not { IsStatic: true } || setting.FieldType != typeof(bool) || count is not { IsStatic: true })
                return;

            ShowButton = AccessTools.StaticFieldRefAccess<bool>(setting);
            NewCount = Delegate.CreateDelegate(typeof(Func<int>), count, false) as Func<int>;
            DrawButton = Delegate.CreateDelegate(typeof(Action<Rect, List<ModMetaData>>), method, false) as Action<Rect, List<ModMetaData>>;
            return;
        }
    }

    internal static bool Visible => DrawButton != null && NewCount != null && ShowButton() && NewCount() > 0;

    internal static void Draw(Rect header, List<ModMetaData> nativeInactive)
    {
        header.y = header.yMax;
        DrawButton(header, nativeInactive);
    }
}
