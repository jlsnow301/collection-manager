# Collections for RimWorld

Follow Steam Workshop collections from the Mods screen. Following a collection keeps it in your library for later review; it does not subscribe to or enable its mods.

Hover a suggested collection to see whether it came from a collection you follow or from a mod referral. Mod referrals and **Author info** show the providing mod’s package ID and name. Attribution identifies the source; it is not an endorsement.

When a followed collection changes, Collections shows a popup on the title screen. In **Options → Mod settings → Collections**, change this to a top-left notice or turn notifications off. You can still review changes from the Mods screen.

## For mod authors

Put `ModCollection.json` in your mod’s `About` directory, next to `About.xml`:

```json
{
  "collections": [
    {
      "id": "1234567890",
      "label": "Suggested collection",
      "recommend": true,
      "description": "A short description of the collection.",
      "banner": "Art/collection.png",
      "links": [
        { "label": "Community", "url": "https://example.org/community" }
      ]
    }
  ]
}
```

- `id` is the Steam Workshop collection ID. Use the digits from the `id=` part of its Workshop URL. Steam supplies the title and member list; `label` is only used before lookup.
- Set `recommend` to `true` to list it under **Recommendations**. Put multiple entries in the same file to let players follow them together. **Follow selected** adds to the player’s existing library and leaves previously unfollowed collections alone. If a lookup fails, none of the selected collections are followed; deselect the failed entry or retry.
- `description`, `banner`, and `links` are optional. They appear under **Author info** for that collection, attributed to the mod that supplied them. You can provide info for a collection without recommending it. Banner paths are relative to `About` and must point to a bundled PNG (up to 8 MiB, 8,192 pixels per side, and 16,777,216 total pixels). Links must use HTTPS and open only when clicked.
- Keep the file within 256 KiB. Up to 256 collection entries and 16 links per collection are read. For repeated IDs in one file, the first entry wins.

**Preview append…** is a separate player action. It shows which installed mods can be added at the end of the active load order without moving existing mods. It does not download anything or automatically enable missing prerequisites. The player must confirm before the load order changes.

See [local build and installation](scripts/README.md).
