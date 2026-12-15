# Offline verification

## Windows verification tools

- List the release assets before downloading a tool. Match the Windows architecture and the actual archive extension. If `unzip` is unavailable, extract ZIP files with Python’s `zipfile`.
- If AWK rejects a pattern that matches Windows paths, use Python’s `re` with a raw string to avoid shell and AWK escaping conflicts.
- For `dotnet format whitespace scripts/Compatibility/Compatibility.csproj --verify-no-changes`, set `$env:RimWorldPath` to the game install directory first. `dotnet format` rejects the MSBuild `-p:` option accepted by `dotnet build`.

## Isolated builds

- When an out-of-tree project compiles `Source/**/*.cs`, exclude `Source/obj` and `Source/bin` so generated attributes aren’t compiled twice.
- `Source/Collections.csproj` sets its own `OutputPath`. Pass an explicit temporary `-p:OutputPath=...` to keep the verification DLL out of `Assemblies/`; `--artifacts-path` alone can still write there.

## Installed API probes

- For `RimWorld.Page_ModsConfig.DoBottomButtons`, reflect with `BindingFlags.DeclaredOnly` or the exact `(Rect)` signature. The base `Page` also declares a method with that name.
- Inspect forwarded Steamworks types in the installed `com.rlabrecque.steamworks.net.dll`, not in `Assembly-CSharp.dll`.
- Reference the installed `UnityStubs.dll` for `UnityEngine.Rect`; Waylith does not ship `UnityEngine.CoreModule.dll`.

## Offline UI harnesses

- For the full interaction patch pass, run `CollectionsIntegration`’s static constructor. Don’t call `PatchAll` separately: first use of `CollectionsIntegration` will apply the transpilers again.
- Assign `Verse.UI.screenWidth` and `Verse.UI.screenHeight` directly in popup fixtures. They are fields, not properties with getter methods to patch.
- Give `CollectionsWindow` an isolated `CollectionProfile` before constructing it; Unity stubs don’t provide a save-data path.
- Patch drawing helpers before their callers so the JIT can’t inline unpatched helpers that initialize Verse fonts.
- If `Mouse.IsOver` triggers shader initialization, stub the input-blocked getter while retaining the installed hit test. Skip `FloatMenuOption.SetSizeMode` in the harness to avoid native font initialization.
- To verify the last row of a virtualized collection list, scroll to the maximum for the current viewport. A fixed offset can miss the bottom when headers or toolbars change height.

### Just Added What? header replay

- When loading its legacy DLL offline, forward the required `UnityEngine.CoreModule` and `UnityEngine.TextRenderingModule` types to `UnityStubs` through assemblies with the original names. The .NET resolver rejects a differently named assembly.
- Supply plain tooltip text and formatted translations. Intercept divider and highlight drawing before shader initialization. Run the fixture’s row-suppression prefix at `Priority.Last` so the mod’s highlight prefix runs first.
- Record rectangles from both toolbar and header button adapters. Check for a 4px gap with new items under All, Mine, and a collection filter. Click **Mark all read** and verify the Disabled filter regains full width, as it should when the button is disabled or the mod is absent.
