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
using SubscriptionRequest = Collections.SubscriptionQueue<Collections.CollectionProfile>.Request;

namespace Collections;

[StaticConstructorOnStartup]
internal static class CollectionsIntegration
{
    private static readonly Dictionary<ulong, ModMetaData> installed = new();
    private static readonly HashSet<ulong> subscribedIds = new();
    private static PublishedFileId_t[] subscribedItems = [];
    private static long refreshSubscriptionsAt;
    private static readonly WorkshopModIdentity workshopIdentity = new();
    private static bool refreshingInstalledMods;
    private static readonly SubscriptionQueue<CollectionProfile> subscriptionQueue = new(
        Environment.TickCount64, static () => Profile, SubscriptionRestriction);
    private static CollectionProfile profile;

    static CollectionsIntegration()
    {
        new Harmony("shadowh4nd.collections").PatchAll(typeof(CollectionsIntegration).Assembly);
        RefreshInstalledMods();
    }

    internal static CollectionProfile Profile => profile ??= LoadProfile();

    private static CollectionProfile LoadProfile()
    {
        var directory = GenFilePaths.ConfigFolderPath;
        var current = new CollectionProfile(Path.Combine(directory, "Collections.xml"));
        if (ModLister.GetActiveModWithIdentifier("Garethp.ModlistConfigurator", ignorePostfix: true) == null)
            return current;

        try
        {
            current.FollowPreset(CollectionPreset.Read(Path.Combine(directory, CollectionPreset.FileName)));
        }
        catch (FileNotFoundException)
        {
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or System.Xml.XmlException)
        {
            Log.Warning($"Collection Manager could not import {CollectionPreset.FileName}: {error.Message}");
        }
        return current;
    }

    internal static ModMetaData Installed(ulong id) => installed.GetValueOrDefault(id);

    internal static ulong PublishedFileId(ModMetaData mod) => workshopIdentity.PublishedFileId(mod);

    internal static string SubscriptionError(ulong id) => subscriptionQueue.Error(id);

    internal static bool CanReadSteamState => SteamManager.Initialized;
    internal static bool SteamOnline => CanReadSteamState && SteamUser.BLoggedOn();
    internal static long SubscriptionVersion => subscriptionQueue.Version;
    internal static long InstalledVersion { get; private set; }
    internal static int QueuedSubscriptionCount => subscriptionQueue.Count;

    internal static void RefreshSubscriptions(long now)
    {
        if (now < refreshSubscriptionsAt)
            return;

        var count = SteamUGC.GetNumSubscribedItems(true);
        if (subscribedItems.Length < count)
            subscribedItems = new PublishedFileId_t[count];

        var received = count == 0 ? 0 : SteamUGC.GetSubscribedItems(subscribedItems, (uint)subscribedItems.Length, true);
        subscribedIds.Clear();
        for (var i = 0; i < received; i++)
            subscribedIds.Add((ulong)subscribedItems[i]);
        refreshSubscriptionsAt = now + 500;
    }

    internal static bool IsSubscribed(ulong id) => subscribedIds.Contains(id);

    internal static void ViewInSteam(ulong id) => SteamUtility.OpenWorkshopPage(new PublishedFileId_t(id));

    internal static void ViewInBrowser(ulong id) => Application.OpenURL($"https://steamcommunity.com/sharedfiles/filedetails/?id={id}");

    private static EItemState ItemState(ulong id) => (EItemState)SteamUGC.GetItemState(new PublishedFileId_t(id));

    private static bool IsSubscribed(EItemState state) => (state & EItemState.k_EItemStateSubscribed) != 0;

    internal static bool CanSubscribe(CollectionProfile current, ulong id, bool online, bool subscribed) =>
        online && !subscribed && PendingSubscription(id) == null && SubscriptionRestriction(current, id, subscribe: true) == null;

    internal static string SubscriptionBlock(CollectionProfile current, ulong id, bool subscribe, bool online) =>
        PendingSubscription(id) ?? SubscriptionRestriction(current, id, subscribe) ?? (!online ? "Steam offline"
        : IsSubscribed(id) == subscribe ? subscribe ? "Already subscribed" : "Already unsubscribed"
        : null);

    private static string SubscriptionRestriction(CollectionProfile current, ulong id, bool subscribe) =>
        subscribe && !(current ?? Profile).AllowsSubscription(id) ? "Additions blocked"
        : subscribe && Installed(id) != null ? "Installed" : null;

    internal static string PendingSubscription(ulong id) => subscriptionQueue.Status(id);

    internal static string SubscriptionStatus(ulong id, bool online, ModMetaData installed)
    {
        if (PendingSubscription(id) is { } pending) return pending;

        if (SubscriptionError(id) != null) return "Failed";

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
        var current = Profile;

        foreach (var id in ids)
            QueueSubscription(id, subscribe: true, current);
    }

    internal static bool QueueSubscription(ulong id, bool subscribe, CollectionProfile current = null, Action started = null,
        Func<bool> stillEligible = null) => subscriptionQueue.TryEnqueue(id, subscribe, current, started, stillEligible);

    private static void DispatchQueuedSubscription() => subscriptionQueue.Dispatch<SteamAPICall_t>(Environment.TickCount64,
        static () => SteamOnline, static id => IsSubscribed(ItemState(id)), StartRequest, TrackRequest, LogSubscriptionInterruption);

    private static SteamAPICall_t? StartRequest(SubscriptionRequest request)
    {
        var item = new PublishedFileId_t(request.Id);
        var call = request.Subscribe ? SteamUGC.SubscribeItem(item) : SteamUGC.UnsubscribeItem(item);
        return call == SteamAPICall_t.Invalid ? null : call;
    }

    private static void TrackRequest(SubscriptionRequest request, SteamAPICall_t call)
    {
        var id = request.Id;
        var subscribe = request.Subscribe;
        var action = subscribe ? "subscription" : "unsubscription";
        if (subscribe)
            Track<RemoteStorageSubscribePublishedFileResult_t>(response => response.m_eResult);
        else
            Track<RemoteStorageUnsubscribePublishedFileResult_t>(response => response.m_eResult);

        void Track<T>(Func<T, EResult> getResult) where T : struct
        {
            var callback = CallResult<T>.Create((response, failed) => subscriptionQueue.Complete(id,
                failed ? $"Steam could not complete the {action}."
                : getResult(response) is var result && result != EResult.k_EResultOK ? $"Steam {action} failed: {result}." : null));
            subscriptionQueue.Track(id, subscribe, callback);
            callback.Set(call);
        }
    }

    private static void LogSubscriptionInterruption(ulong id, string reason) =>
        Log.Warning($"Collections: queued Workshop request for {id} paused: {reason}.");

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
            subscriptionQueue.Invalidate();
            var mods = ModLister.AllInstalledMods;
            workshopIdentity.Rebuild(
                WorkshopItems.AllSubscribedItems.Where(item => item is WorkshopItem_Mod),
                mods,
                installed);
            InstalledVersion++;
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
            DispatchQueuedSubscription();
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

