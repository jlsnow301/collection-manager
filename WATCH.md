# WATCH

The settings override and audit reference lookups were blocked because no C# language server is installed.

Waylith API probes: `QuickSearchWidget` is in `RimWorld`, not `Verse`. Use `RimWorld.QuickSearchWidget` when checking Addons search reset.

For a second anchored edit after a partial diff, use lines displayed under the new snapshot tag; a previous snapshot’s context was rejected.

Settings replay: Scribe writes `False` rather than `false`. A case-sensitive lowercase XML assertion rejected a correctly saved opt-out.

Offline settings load needs a `Prefs.LogVerbose` value for Scribe’s profiler and the mod assembly in its running content pack. Missing preferences caused `FinalizeLoading` to fail before the saved setting could be checked.

Run `lsp status` from the project directory; a temporary API extraction directory changes shell path resolution.
