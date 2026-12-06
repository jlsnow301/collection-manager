using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using RimWorld;
using Steamworks;
using UnityEngine;
using Verse;
using Verse.Steam;

namespace Collections;

[StaticConstructorOnStartup]
internal static class CollectionsIntegration
{
    private static readonly Dictionary<ulong, ModMetaData> installed = new();
    private static readonly Dictionary<ulong, (bool Subscribe, IDisposable Callback)> subscriptionRequests = new();
    private static readonly Dictionary<ulong, string> subscriptionErrors = new();
    private static readonly Func<Page_ModsConfig, ModMetaData, bool> TryEnable =
        AccessTools.DeclaredMethod(typeof(Page_ModsConfig), "TrySetModActive").CreateDelegate<Func<Page_ModsConfig, ModMetaData, bool>>();
    private static CollectionProfile profile;

    static CollectionsIntegration() => new Harmony("undefined.collections").PatchAll(typeof(CollectionsIntegration).Assembly);

    internal static CollectionProfile Profile => profile ??= new CollectionProfile(Path.Combine(GenFilePaths.ConfigFolderPath, "Collections.json"));
    internal static ModMetaData Installed(ulong id) => installed.GetValueOrDefault(id);
    internal static void Enable(Page_ModsConfig page, ModMetaData mod) => TryEnable(page, mod);
    internal static string SubscriptionError(ulong id) => subscriptionErrors.GetValueOrDefault(id);
    internal static bool SteamOnline => SteamManager.Initialized;
    internal static bool IsSubscribed(ulong id) => IsSubscribed(ItemState(id));

    internal static void ViewInSteam(ulong id) => SteamUtility.OpenWorkshopPage(new PublishedFileId_t(id));
    internal static void ViewInBrowser(ulong id) => Application.OpenURL($"https://steamcommunity.com/sharedfiles/filedetails/?id={id}");

    private static EItemState ItemState(ulong id) => (EItemState)SteamUGC.GetItemState(new PublishedFileId_t(id));
    private static bool IsSubscribed(EItemState state) => (state & EItemState.k_EItemStateSubscribed) != 0;

    internal static bool CanSubscribe(ulong id) => Installed(id) == null && CanSetSubscription(id, subscribe: true);

    private static bool CanSetSubscription(ulong id, bool subscribe) => SteamOnline &&
        !subscriptionRequests.ContainsKey(id) && IsSubscribed(id) != subscribe;

    internal static string PendingSubscription(ulong id) => subscriptionRequests.TryGetValue(id, out var request)
        ? request.Subscribe ? "Subscribing…" : "Unsubscribing…"
        : null;

    internal static string SubscriptionStatus(ulong id)
    {
        if (!SteamOnline) return "Offline";
        if (PendingSubscription(id) is { } pending) return pending;
        var state = ItemState(id);
        if (IsSubscribed(state))
            return (state & EItemState.k_EItemStateInstalled) == 0 ? "Downloading…" : "Not loaded";
        return subscriptionErrors.ContainsKey(id) ? "Failed" : null;
    }

    internal static void Subscribe(ulong id)
    {
        if (Installed(id) == null)
            SetSubscription(id, subscribe: true);
    }

    internal static bool SetSubscription(ulong id, bool subscribe)
    {
        if (!CanSetSubscription(id, subscribe))
            return false;
        subscriptionErrors.Remove(id);
        var item = new PublishedFileId_t(id);
        var action = subscribe ? "subscription" : "unsubscription";
        var call = subscribe ? SteamUGC.SubscribeItem(item) : SteamUGC.UnsubscribeItem(item);
        if (call == SteamAPICall_t.Invalid)
        {
            subscriptionErrors[id] = $"Steam could not start the {action}.";
            return false;
        }

        if (subscribe)
            Track<RemoteStorageSubscribePublishedFileResult_t>(response => response.m_eResult);
        else
            Track<RemoteStorageUnsubscribePublishedFileResult_t>(response => response.m_eResult);
        return true;

        void Track<T>(Func<T, EResult> getResult) where T : struct
        {
            var callback = CallResult<T>.Create((response, failed) =>
            {
                subscriptionRequests.Remove(id, out var request);
                request.Callback.Dispose();
                if (failed)
                    subscriptionErrors[id] = $"Steam could not complete the {action}.";
                else if (getResult(response) is var result && result != EResult.k_EResultOK)
                    subscriptionErrors[id] = $"Steam {action} failed: {result}.";
            });
            subscriptionRequests.Add(id, (subscribe, callback));
            callback.Set(call);
        }
    }

    internal static void OpenChanges(CollectionProfile current, ulong collectionId = 0)
    {
        if (current.Changes.Count != 0 && !Find.WindowStack.IsOpen(typeof(CollectionChangesDialog)))
            Find.WindowStack.Add(new CollectionChangesDialog(current, collectionId));
    }

    private static void RefreshInstalledMods()
    {
        installed.Clear();
        foreach (var mod in ModLister.AllInstalledMods)
        {
            var id = (ulong)mod.GetPublishedFileId();
            if (id != 0 && (!installed.TryGetValue(id, out var match) || (!match.Active && mod.Active)))
                installed[id] = mod;
        }
    }

    [HarmonyPatch(typeof(ModLister), nameof(ModLister.RebuildModList))]
    private static class ModsRebuilt
    {
        private static void Postfix()
        {
            RefreshInstalledMods();
        }
    }

    [HarmonyPatch(typeof(UIRoot_Entry), nameof(UIRoot_Entry.UIRootUpdate))]
    private static class EntryUpdate
    {
        private static void Postfix()
        {
            var current = Profile;
            current.Update();
            if (current.TakeAnnouncements() != 0)
                OpenChanges(current);
        }
    }
}
