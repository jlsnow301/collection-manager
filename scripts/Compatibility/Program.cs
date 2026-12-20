using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

internal static class Program
{
    private const string Owner = "shadowh4nd.collections";

    public static void Main(string[] args)
    {
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            var path = Path.Combine(args[0], name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };
        Verify(Assembly.LoadFrom(args[1]));
    }

    private static void Verify(Assembly mod)
    {
        var harmony = typeof(Harmony).Assembly;
        Console.WriteLine($"Harmony {harmony.GetName().Version}: {harmony.Location}");
        var page = typeof(Page_ModsConfig);
        Console.WriteLine($"Game: {page.Assembly.FullName}");
        var closure = AccessTools.Inner(page, "<>c__DisplayClass73_0");
        var rect = typeof(Rect);
        var number = typeof(int);
        var list = typeof(List<ModMetaData>);
        HashSet<MethodBase> expected =
        [
            Method(typeof(ModLister), "RebuildModList"),
            Method(typeof(UIRoot_Entry), "UIRootUpdate"),
            Method(typeof(MainMenuDrawer), "MainMenuOnGUI"),
            Method(typeof(MainMenuDrawer), "DoMainMenuControls", rect, typeof(bool)),
            Method(typeof(Window), "WindowOnGUI"),
            Method(page, "DoWindowContents", rect),
            Method(page, "DoModList", rect, list, typeof(Vector2).MakeByRefType(), number.MakeByRefType(), typeof(Action<int, int>)),
            Method(page, "DoModRow", rect, typeof(ModMetaData), list, number, typeof(bool)),
            Method(page, "GetModIndex", typeof(ModMetaData)),
            Method(page, "onReorderedAction", number, number),
            Method(page, "onMultiReorderedAction", number, number, number, number),
            Method(page, "DoBottomButtons", rect),
            Method(closure, "<DoBottomButtons>b__3"),
            Method(closure, "<DoBottomButtons>b__4")
        ];
        foreach (var method in expected)
            Console.WriteLine($"Expect {method.DeclaringType}.{method}");

        using var fixture = new GameFixture();
        var integration = mod.GetType("Collections.CollectionsIntegration", true);
        RuntimeHelpers.RunClassConstructor(integration.TypeHandle);
        var applied = Harmony.GetAllPatchedMethods().Where(method => Harmony.GetPatchInfo(method).Owners.Contains(Owner)).ToHashSet();
        foreach (var method in expected.Except(applied))
            Console.Error.WriteLine($"Missing {method.DeclaringType}.{method}");
        foreach (var method in applied.Except(expected))
            Console.Error.WriteLine($"Unexpected {method.DeclaringType}.{method}");
        if (!expected.SetEquals(applied))
            throw new InvalidOperationException("Installed patch set differs from the expected targets.");
        Console.WriteLine($"PASS {applied.Count} targets; no missing or unexpected targets.");
        fixture.CheckReorder(mod);
        fixture.CheckSubscriptions(integration);
        fixture.CheckIgnoredFooter(mod, integration);
        ActivationChecks.Run(mod, fixture);
    }

    internal static MethodInfo Method(Type type, string name, params Type[] parameters) =>
        AccessTools.DeclaredMethod(type, name, parameters) ?? throw new MissingMethodException(type.FullName, name);
}
