using System;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace Collections;

internal static class DuplicateCollectionManager
{
    internal static void Disable()
    {
        foreach (var pack in LoadedModManager.RunningModsListForReading)
        {
            // 12 hours after my screenshot is extremely sus
            if (!string.Equals(pack.PackageIdPlayerFacing, "ferny.themingformodpack", StringComparison.OrdinalIgnoreCase))
                continue;

            foreach (var assembly in pack.assemblies.loadedAssemblies)
            {
                if (assembly.GetName().Name != "ProgressionTheming")
                    continue;

                Patch(assembly);
                return;
            }
        }
    }

    private static void Patch(Assembly assembly)
    {
        var harmony = new Harmony("shadowh4nd.collections.duplicateManager");
        try
        {
            var bar = Hook("MainMenuDrawer_Patch", "Postfix");
            var fetch = Hook("ModpackChecker", "StartFetch");
            if (bar == null || fetch == null)
            {
                Log.Warning("Collection Manager: duplicate title screen manager hooks changed; leaving it enabled.");
                return;
            }

            var skip = new HarmonyMethod(typeof(DuplicateCollectionManager), nameof(Skip));
            harmony.Patch(bar, prefix: skip);
            harmony.Patch(fetch, prefix: skip);
        }
        catch (Exception error) when (error is HarmonyException or TypeLoadException or MissingMemberException or System.IO.FileNotFoundException or InvalidProgramException)
        {
            harmony.UnpatchAll(harmony.Id);
            Log.Warning($"Collection Manager: could not disable the duplicate title screen manager: {error.Message}");
        }

        MethodInfo Hook(string type, string method)
        {
            var target = assembly.GetType("ProgressionTheming." + type)?.GetMethod(method,
                BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly, null, Type.EmptyTypes, null);
            return target?.ReturnType == typeof(void) && !target.IsGenericMethod ? target : null;
        }
    }

    private static bool Skip() => false;
}
