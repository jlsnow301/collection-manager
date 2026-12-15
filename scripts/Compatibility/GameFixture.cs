using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using RimWorld;
using Steamworks;
using UnityEngine;
using Verse;
using Verse.Steam;
using static Program;

internal sealed class GameFixture : IDisposable
{
    private static readonly DirectoryInfo Config = Directory.CreateTempSubdirectory("collections-compat-");
    private static readonly List<string> Buttons = [];
    private static int bulkReads;
    private readonly Harmony isolation = new("collections.offline.fixture");

    internal GameFixture()
    {
        File.WriteAllText(Path.Combine(Config.FullName, "ModsConfig.xml"), "<ModsConfigData><activeMods/><knownExpansions/></ModsConfigData>");
        Prefix(AccessTools.PropertyGetter(typeof(GenFilePaths), nameof(GenFilePaths.ConfigFolderPath)), nameof(ConfigPath));
        Prefix(Method(typeof(ModLister), "RebuildModList"));
        Prefix(Method(typeof(ModsConfig), "Save"));
        Prefix(Method(typeof(SteamUGC), "GetNumSubscribedItems", typeof(bool)), nameof(Count));
        Prefix(Method(typeof(SteamUGC), "GetSubscribedItems", typeof(PublishedFileId_t[]), typeof(uint), typeof(bool)), nameof(Items));
        Prefix(Method(typeof(Widgets), "ButtonText", typeof(Rect), typeof(string), typeof(bool), typeof(bool), typeof(bool), typeof(TextAnchor?)), nameof(Button));
    }

    private void Prefix(MethodInfo method, string hook = nameof(Skip)) =>
        isolation.Patch(method, prefix: new HarmonyMethod(typeof(GameFixture), hook));

    private static bool Skip() => false;

    private static bool ConfigPath(ref string __result)
    {
        __result = Config.FullName;
        return false;
    }

    private static bool Count(ref uint __result)
    {
        __result = bulkReads == 0 ? 2000U : 1U;
        return false;
    }

    private static bool Items(PublishedFileId_t[] __0, ref uint __result)
    {
        Count(ref __result);
        for (var i = 0; i < __result; i++)
            __0[i] = new PublishedFileId_t((ulong)i + 1);
        bulkReads++;
        return false;
    }

    private static bool Button(string __1)
    {
        Buttons.Add(__1);
        return false;
    }

    internal void CheckSubscriptions(Type integration)
    {
        var refresh = Method(integration, "RefreshSubscriptions", typeof(long)).CreateDelegate<Action<long>>();
        var subscribed = Method(integration, "IsSubscribed", typeof(ulong)).CreateDelegate<Func<ulong, bool>>();
        refresh(1000);
        refresh(1499);
        if (bulkReads != 1 || !subscribed(2000) || subscribed(2001))
            throw new InvalidOperationException("Incorrect shared subscription snapshot.");
        refresh(1500);
        if (bulkReads != 2 || subscribed(2000) || !subscribed(1))
            throw new InvalidOperationException("Stale subscriptions after refresh.");
        Console.WriteLine("PASS shared Steam snapshot, 2000 IDs, cooldown and removal.");
    }

    internal void CheckIgnoredFooter(Assembly mod, Type integration)
    {
        var profile = AccessTools.Property(integration, "Profile").GetValue(null);
        var type = mod.GetType("Collections.CollectionChangesDialog", true);
        var dialog = AccessTools.Constructor(type, [profile.GetType(), typeof(ulong), typeof(bool)]).Invoke([profile, 0UL, true]);
        Method(type, "DrawFooter", typeof(Rect)).Invoke(dialog, [new Rect(0, 0, 900, 600)]);
        if (!Buttons.SequenceEqual(["Close"]))
            throw new InvalidOperationException($"Unexpected ignored footer: {string.Join(", ", Buttons)}");
        Console.WriteLine("PASS ignored manager draws only Close with no changes.");
    }

    internal void CheckReorder(Assembly mod)
    {
        List<ModMetaData> rows = [];
        List<WorkshopItem> workshop = [];
        for (ulong id = 1; id <= 5; id++)
        {
            var item = (ModMetaData)RuntimeHelpers.GetUninitializedObject(typeof(ModMetaData));
            var meta = Activator.CreateInstance(AccessTools.Inner(typeof(ModMetaData), "ModMetaDataInternal"), nonPublic: true);
            var package = $"fixture.mod{id}";
            item.packageIdLowerCase = package;
            item.enabled = true;
            var root = new DirectoryInfo(Path.Combine(Config.FullName, id.ToString()));
            Set(meta, "name", package);
            Set(meta, "packageId", package);
            Set(item, "meta", meta);
            Set(item, "rootDirInt", root);
            Set(item, "source", ContentSource.SteamWorkshop);
            var sub = (WorkshopItem_Mod)RuntimeHelpers.GetUninitializedObject(typeof(WorkshopItem_Mod));
            Set(sub, "directoryInt", root);
            Set(sub, "pfidInt", new PublishedFileId_t(id));
            workshop.Add(sub);
            rows.Add(item);
        }
        var byId = rows.ToDictionary(row => row.PackageId, row => new List<ModMetaData> { row });
        AccessTools.Field(typeof(ModLister), "mods").SetValue(null, rows);
        AccessTools.Field(typeof(ModLister), "modsByPackageId").SetValue(null, byId);
        AccessTools.Field(typeof(ModLister), "modsByPackageIdIgnorePostfix").SetValue(null, byId);
        AccessTools.Field(typeof(WorkshopItems), "subbedItems").SetValue(null, workshop);
        foreach (var row in rows)
            row.Active = true;
        ModLister.RebuildModList();
        var page = new Page_ModsConfig();
        var type = mod.GetType("Collections.AddonsPage", true);
        var lists = (rows, new List<ModMetaData>());
        var project = Method(type, "ProjectLists", lists.GetType(), typeof(Page_ModsConfig));
        project.Invoke(null, [lists, page]);
        var views = AccessTools.Field(type, "Views").GetValue(null);
        object[] args = [page, null];
        AccessTools.Method(views.GetType(), "TryGetValue").Invoke(views, args);
        var view = args[1];
        Method(type, "Choose", typeof(bool), typeof(ulong?)).Invoke(view, [true, 0UL]);
        var filter = Method(type, "FilterFor", typeof(bool)).Invoke(view, [true]);
        var members = (HashSet<ulong>)AccessTools.Field(filter.GetType(), "memberIds").GetValue(filter);
        members.UnionWith([2, 4]);
        project.Invoke(null, [lists, page]);
        var visible = (List<ModMetaData>)Method(type, "VisibleList", typeof(bool)).Invoke(view, [true]);
        if (!visible.SequenceEqual(new[] { rows[0], rows[2], rows[4] }))
            throw new InvalidOperationException("Mine did not hide the two Workshop members.");
        Set(page, "selectedMods", new List<ModMetaData> { rows[4] });
        Set(page, "modListsDirty", true);
        Method(typeof(Page_ModsConfig), "onReorderedAction", typeof(int), typeof(int)).Invoke(page, [2, 0]);
        if (!ModsConfig.ActiveModsInLoadOrder.SequenceEqual(new[] { rows[4], rows[0], rows[1], rows[2], rows[3] }))
            throw new InvalidOperationException("Filtered drag moved the wrong mod.");
        Console.WriteLine("PASS installed onReorderedAction and ModsConfig.TryReorder, two hidden rows.");
    }

    private static void Set(object target, string name, object value) => AccessTools.Field(target.GetType(), name).SetValue(target, value);

    public void Dispose() => Config.Delete(recursive: true);
}
