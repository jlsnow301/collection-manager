using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
    private static readonly WorkshopModIdentity workshopIdentity = new();
    private static bool refreshingInstalledMods;
    private static readonly Dictionary<ulong, (bool Subscribe, IDisposable Callback)> subscriptionRequests = new();
    private static readonly Dictionary<ulong, string> subscriptionErrors = new();
    private static readonly Queue<ulong> subscriptionQueue = new();
    private static readonly HashSet<ulong> queuedSubscriptions = new();
    private static long nextSubscriptionAt = Environment.TickCount64;
    private static CollectionProfile profile;

    static CollectionsIntegration()
    {
        new Harmony("undefined.collections").PatchAll(typeof(CollectionsIntegration).Assembly);
        RefreshInstalledMods();
    }

    internal static CollectionProfile Profile => profile ??= new CollectionProfile(Path.Combine(GenFilePaths.ConfigFolderPath, "Collections.json"));
    internal static ModMetaData Installed(ulong id) => installed.GetValueOrDefault(id);
    internal static ulong PublishedFileId(ModMetaData mod) => workshopIdentity.PublishedFileId(mod);
    internal static string SubscriptionError(ulong id) => subscriptionErrors.GetValueOrDefault(id);
    internal static bool CanReadSteamState => SteamManager.Initialized;
    internal static bool SteamOnline => CanReadSteamState && SteamUser.BLoggedOn();
    internal static long SubscriptionVersion { get; private set; }
    internal static int QueuedSubscriptionCount => subscriptionQueue.Count;
    internal static bool IsSubscribed(ulong id) => CanReadSteamState && IsSubscribed(ItemState(id));

    internal static void ViewInSteam(ulong id) => SteamUtility.OpenWorkshopPage(new PublishedFileId_t(id));
    internal static void ViewInBrowser(ulong id) => Application.OpenURL($"https://steamcommunity.com/sharedfiles/filedetails/?id={id}");

    private static EItemState ItemState(ulong id) => (EItemState)SteamUGC.GetItemState(new PublishedFileId_t(id));
    private static bool IsSubscribed(EItemState state) => (state & EItemState.k_EItemStateSubscribed) != 0;

    internal static bool CanSubscribe(CollectionProfile current, ulong id, bool online) =>
        SubscriptionBlock(current, id, subscribe: true, online) == null;

    internal static string SubscriptionBlock(CollectionProfile current, ulong id, bool subscribe, bool online) =>
        LocalSubscriptionBlock(current, id, subscribe) ?? (!online ? "Steam offline"
        : IsSubscribed(id) == subscribe ? subscribe ? "Already subscribed" : "Already unsubscribed"
        : null);

    private static string LocalSubscriptionBlock(CollectionProfile current, ulong id, bool subscribe) =>
        PendingSubscription(id) ?? (subscribe && !(current ?? Profile).AllowsSubscription(id) ? "Additions blocked"
        : subscribe && Installed(id) != null ? "Installed" : null);

    internal static string PendingSubscription(ulong id) => subscriptionRequests.TryGetValue(id, out var request)
        ? request.Subscribe ? "Subscribing…" : "Unsubscribing…"
        : queuedSubscriptions.Contains(id) ? "Queued for subscription…" : null;

    internal static string SubscriptionStatus(ulong id, bool online, ModMetaData installed)
    {
        if (PendingSubscription(id) is { } pending) return pending;
        if (subscriptionErrors.ContainsKey(id)) return "Failed";
        if (installed != null) return installed.Active ? "Enabled" : "Disabled";
        if (!CanReadSteamState) return "Offline";
        var state = ItemState(id);
        if (!IsSubscribed(state)) return online ? "Not subscribed" : "Offline";
        if ((state & EItemState.k_EItemStateInstalled) != 0) return "Not loaded";
        if ((state & EItemState.k_EItemStateDownloading) != 0) return "Downloading…";
        if ((state & EItemState.k_EItemStateDownloadPending) != 0) return "Download pending";
        return "Subscribed · not installed";
    }

    internal static void QueueSubscriptions(IEnumerable<ulong> ids)
    {
        if (subscriptionQueue.Count != 0)
            return;
        foreach (var id in ids)
            if (queuedSubscriptions.Add(id))
                subscriptionQueue.Enqueue(id);
        if (subscriptionQueue.Count != 0)
            SubscriptionVersion++;
    }

    private static void DispatchQueuedSubscription(CollectionProfile current)
    {
        if (subscriptionQueue.Count == 0)
            return;
        var now = Environment.TickCount64;
        if (now < nextSubscriptionAt)
            return;
        nextSubscriptionAt = now + 100;
        if (!SteamOnline)
            return;

        var id = subscriptionQueue.Dequeue();
        queuedSubscriptions.Remove(id);
        if (!SetSubscription(id, subscribe: true, current))
            SubscriptionVersion++;
    }

    internal static bool SetSubscription(ulong id, bool subscribe, CollectionProfile current = null)
    {
        if (LocalSubscriptionBlock(current, id, subscribe) != null || !SteamOnline ||
            IsSubscribed(id) == subscribe || !SteamOnline)
            return false;
        SubscriptionVersion++;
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
                SubscriptionVersion++;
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
        if (refreshingInstalledMods)
            return;
        refreshingInstalledMods = true;
        try
        {
            SubscriptionVersion++;
            var mods = ModLister.AllInstalledMods;
            workshopIdentity.Rebuild(
                WorkshopItems.AllSubscribedItems.Where(item => item is WorkshopItem_Mod),
                mods,
                installed);
        }
        finally
        {
            refreshingInstalledMods = false;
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
            DispatchQueuedSubscription(current);
            if (current.TakeAnnouncements() != 0)
                TitleScreenNotifications.QueueChangeNotification();
        }
    }

    [HarmonyPatch(typeof(MainMenuDrawer), nameof(MainMenuDrawer.MainMenuOnGUI))]
    private static class MainMenuNotificationDraw
    {
        private static void Postfix()
        {
            TitleScreenNotifications.DrawOnMainMenu();
        }
    }

}
