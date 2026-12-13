# Collections for RimWorld

Follow Steam Workshop collections from the Mods screen. Following a collection keeps it in your library for later review; it does not subscribe to or enable its mods.

The first time you open **Mods** with Collection Manager installed, a short tour highlights **Collections** and explains how to follow collections, review changes, and ignore mods. You can skip it at any time.

Enable and disable mods from **Addons**. **Collections** manages what you follow and subscribe to without changing your active load order.

Queued requests run from the title screen only and pause while a save is loaded. The queue makes up to five dispatch attempts every 100 ms; bulk actions use the same pace. A queued request is not a download; check each mod’s row for its status.

Hover a nested Workshop collection suggestion to see which collection suggested it. Attribution identifies the source; it is not an endorsement.

When a followed collection changes, a **!** appears next to **Mods** on the title screen. Click it to open **Collection Changes**, or review changes from the Mods screen.

**Collection Changes** won’t unsubscribe from enabled mods. To remove one deliberately, manage it from **Addons**. Bulk subscribe shows how many selected items are hidden by search or filters.

Using **Ignore** in a collection’s details hides that mod’s changes in **Collection Changes** for every collection you follow. Use **Manage ignored mods** to unignore it. This does not change your Steam subscriptions or stop Steam from updating subscribed mods.

## Auto Mod Config presets

For a modpack, enable Auto Mod Config and Collection Manager. In your enabled Auto Mod Config preset mod, add `Settings/Mod_shadowh4nd.collections_CollectionPreset.xml` next to your other settings files. The preset mod still needs its usual `ModlistPresetDef` under `Defs/`.

```xml
<CollectionPreset>
  <collectionIds>1234567890 2345678901</collectionIds>
</CollectionPreset>
```

Use the numeric IDs from your Steam collection URLs, separated by whitespace. Ship one collection preset file per modpack and bump the preset's `version` when changing the IDs. Keep `collectionIds` as one text field so Auto Mod Config can update it.

Collection Manager follows missing collections without subscribing to or enabling their mods. Removing an ID from the preset does not unfollow it, and an unfollow done by the player is respected on later launches. Players can still follow collections manually without Auto Mod Config. Existing follows, review history, and ignored mods migrate to XML on first load; the old files are left untouched as backups.

See [local build and installation](scripts/README.md).
