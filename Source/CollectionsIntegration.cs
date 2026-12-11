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
    private static readonly Queue<SubscriptionRequest> subscriptionQueue = new();
    private static readonly Dictionary<ulong, bool> queuedSubscriptionActions = new();
    private static long nextSubscriptionAt = Environment.TickCount64;
    private static bool subscriptionInterruptionLogged;
    private static CollectionProfile profile;

    private sealed record SubscriptionRequest(ulong Id, bool Subscribe, CollectionProfile Profile, Action Started);

    static CollectionsIntegration()
    {
        new Harmony("undefined.collections").PatchAll(typeof(CollectionsIntegration).Assembly);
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

    internal static string SubscriptionError(ulong id) => subscriptionErrors.GetValueOrDefault(id);

    internal static bool CanReadSteamState => SteamManager.Initialized;
    internal static bool SteamOnline => CanReadSteamState && SteamUser.BLoggedOn();
    internal static long SubscriptionVersion { get; private set; }
    internal static long InstalledVersion { get; private set; }
    internal static int QueuedSubscriptionCount => subscriptionQueue.Count;

    internal static bool IsSubscribed(ulong id) => CanReadSteamState && IsSubscribed(ItemState(id));

    internal static void ViewInSteam(ulong id) => SteamUtility.OpenWorkshopPage(new PublishedFileId_t(id));

    internal static void ViewInBrowser(ulong id) => Application.OpenURL($"https://steamcommunity.com/sharedfiles/filedetails/?id={id}");

    private static EItemState ItemState(ulong id) => (EItemState)SteamUGC.GetItemState(new PublishedFileId_t(id));

    private static bool IsSubscribed(EItemState state) => (state & EItemState.k_EItemStateSubscribed) != 0;

    internal static bool CanSubscribe(CollectionProfile current, ulong id, bool online, bool subscribed) =>
        online && !subscribed && LocalSubscriptionBlock(current, id, subscribe: true) == null;

    internal static string SubscriptionBlock(CollectionProfile current, ulong id, bool subscribe, bool online) =>
        LocalSubscriptionBlock(current, id, subscribe) ?? (!online ? "Steam offline"
        : IsSubscribed(id) == subscribe ? subscribe ? "Already subscribed" : "Already unsubscribed"
        : null);

    private static string LocalSubscriptionBlock(CollectionProfile current, ulong id, bool subscribe, bool includeQueued = true) =>
        (includeQueued ? PendingSubscription(id) : subscriptionRequests.ContainsKey(id) ? "Request pending" : null)
        ?? (subscribe && !(current ?? Profile).AllowsSubscription(id) ? "Additions blocked"
        : subscribe && Installed(id) != null ? "Installed" : null);

    internal static string PendingSubscription(ulong id) => subscriptionRequests.TryGetValue(id, out var request)
        ? request.Subscribe ? "Subscribing…" : "Unsubscribing…"
        : queuedSubscriptionActions.TryGetValue(id, out var subscribe)
            ? subscribe ? "Queued for subscription…" : "Queued for unsubscription…"
            : null;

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
        var current = Profile;

        foreach (var id in ids)
            QueueSubscription(id, subscribe: true, current);
    }

    internal static bool QueueSubscription(ulong id, bool subscribe, CollectionProfile current = null, Action started = null)
    {
        if (id == 0 || LocalSubscriptionBlock(current, id, subscribe) != null)
            return false;

        queuedSubscriptionActions.Add(id, subscribe);
        subscriptionQueue.Enqueue(new(id, subscribe, current ?? Profile, started));
        SubscriptionVersion++;

        return true;
    }

    private static void DispatchQueuedSubscription()
    {
        if (subscriptionQueue.Count == 0)
        {
            subscriptionInterruptionLogged = false;

            return;
        }

        var now = Environment.TickCount64;
        if (now < nextSubscriptionAt)
            return;

        nextSubscriptionAt = now + 100;

        for (var attempt = 0; attempt < 5 && subscriptionQueue.Count != 0; attempt++)
        {
            var request = subscriptionQueue.Peek();
            if (!SteamOnline)
            {
                LogSubscriptionInterruption(request.Id, "Steam is offline");
                break;
            }

            var blocked = LocalSubscriptionBlock(request.Profile, request.Id, request.Subscribe, includeQueued: false) != null;
            if (blocked || IsSubscribed(request.Id) == request.Subscribe)
            {
                RemoveQueuedSubscription(request.Id);
                SubscriptionVersion++;
                continue;
            }

            var item = new PublishedFileId_t(request.Id);
            var call = request.Subscribe ? SteamUGC.SubscribeItem(item) : SteamUGC.UnsubscribeItem(item);
            if (call == SteamAPICall_t.Invalid)
            {
                if (!SteamOnline)
                {
                    LogSubscriptionInterruption(request.Id, "Steam went offline while sending the request");
                    break;
                }

                subscriptionErrors[request.Id] = $"Steam could not start the {(request.Subscribe ? "subscription" : "unsubscription")}.";
                RemoveQueuedSubscription(request.Id);
                SubscriptionVersion++;
                continue;
            }

            RemoveQueuedSubscription(request.Id);
            subscriptionErrors.Remove(request.Id);
            TrackRequest(request.Id, request.Subscribe, call);
            subscriptionInterruptionLogged = false;
            SubscriptionVersion++;
            request.Started?.Invoke();
        }

        if (subscriptionQueue.Count == 0)
            subscriptionInterruptionLogged = false;
    }

    private static void RemoveQueuedSubscription(ulong id)
    {
        subscriptionQueue.Dequeue();
        queuedSubscriptionActions.Remove(id);
    }

    private static void TrackRequest(ulong id, bool subscribe, SteamAPICall_t call)
    {
        var action = subscribe ? "subscription" : "unsubscription";
        if (subscribe)
            Track<RemoteStorageSubscribePublishedFileResult_t>(response => response.m_eResult);
        else
            Track<RemoteStorageUnsubscribePublishedFileResult_t>(response => response.m_eResult);

        void Track<T>(Func<T, EResult> getResult) where T : struct
        {
            var callback = CallResult<T>.Create((response, failed) =>
            {
                if (subscriptionRequests.Remove(id, out var request))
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

    private static void LogSubscriptionInterruption(ulong id, string reason)
    {
        if (subscriptionInterruptionLogged)
            return;

        subscriptionInterruptionLogged = true;
        Log.Warning($"Collections: queued Workshop request for {id} paused: {reason}.");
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

