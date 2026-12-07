When opening the repo in Explorer from Bash via PowerShell, `\"` is not a PowerShell quote escape. Pass the resolved path directly to `Start-Process -ArgumentList` when it has no spaces.

Do not source the normalized script through `/dev/fd`: it locates the extractor relative to `BASH_SOURCE`. For Steam library discovery on Windows, use Python `winreg` and parse `libraryfolders.vdf` rather than embedding a quoted regex in PowerShell from Bash.

`dotnet tool install ilspycmd --tool-path` produced a `.cmd` shim on this Windows SDK rather than an `.exe`. Invoke it through Python `subprocess` or PowerShell; non-ASCII decompiler output can use the Windows code page.

`Page_ModsConfig.DoBottomButtons` shares its name with an inherited `Page` method. Runtime probes using reflection need `BindingFlags.DeclaredOnly` or the exact `Rect` parameter list.

Windows can keep a game-loaded mod DLL locked briefly after `taskkill` reports success. When relaunching an isolated smoke test, wait on the process handle before replacing its DLLs.

Windows can block deletion of the Mnemopi SQLite files while omp has them open (`WinError 32`). Close the sessions holding those files before clearing the memories directory.

On this dual-monitor setup, Waylith started on the primary display despite `-monitor 2`. Use DPI-aware `SetWindowPos` with the left display’s bounds, then confirm placement with `Screen.FromHandle`.

Avoid WQL quoting through nested Bash and PowerShell for one process: query `Win32_Process` and filter the known PID with `Where-Object ProcessId -eq`.

Hashline range replacement can reject a valid patch when the final body line matches the next original line (for example, `return;` in two different guards). Replace the enclosing declaration instead.

Inspect forwarded Steamworks types directly in the installed `com.rlabrecque.steamworks.net.dll`; ILSpy cannot decompile them from `Assembly-CSharp.dll`.

Hashline block replacements use `PUT N*:` without an equals sign.

The installed 1.7 search widget is `RimWorld.QuickSearchWidget`, not `Verse.QuickSearchWidget`.

PowerShell display probes can return no text when `exit 0` runs before the formatter flushes. Emit explicit strings for screen bounds and process counts.

Waylith declares `SteamUtility` in `Verse`, not `Verse.Steam`; use `Verse.SteamUtility` when decompiling Workshop link behavior.

A C# primary constructor parameter is not an instance member. Expose the native page through an explicit member before accessing it from the nested details window.

For offline UI geometry checks, reference the installed `UnityStubs.dll`; Waylith defines `UnityEngine.Rect` there and does not ship `UnityEngine.CoreModule.dll`.

Detached windows must remain above the input-absorbing addon page after it regains focus. Keep the details at the normal dialog layer and move the owner to `GameUI` while details are open. Geometry probes should allow subpixel rounding at the desktop edges.

Creating a Windows directory symlink returned `EPERM`. The existing `.claude/skills/ponytail-audit` link is a directory junction; use junctions for local skill links without elevation. Git traverses junctions as directories, so publish relative Git symlinks rather than copies of the skill files.

C# LSP references are unavailable on this workstation until `omnisharp` is on PATH. Use source callers and the Release compiler to validate signature changes in the meantime.

The embedded Bash `pwd` does not support `-W`. Pass `"$PWD"` when a Windows executable needs an absolute workspace path.

For offline popup checks, assign the installed `Verse.UI.screenWidth` and `screenHeight` fields directly; they are not properties and have no Harmony getter targets.

Offline `Mouse.IsOver` can initialize `Widgets` and fail on Waylith shader assets. Replace the input-blocked getter in the harness while retaining the installed `Mouse.IsOver` hit test. Skip `FloatMenuOption.SetSizeMode` in the harness to avoid initializing game fonts.

An interaction smoke test must run `CollectionsIntegration`’s static constructor for the full patch pass. A separate full `PatchAll` followed by first use of the integration double-applies the transpilers.

Temporary smoke projects from archived runs may be gone; create a fresh harness instead of depending on a prior run’s temp directory.

When checking that a virtualized collection list can reach its last row, scroll to the maximum for the current viewport; a fixed offset can miss the bottom after changing title or toolbar height.

Orca does not expose `orchestration worker-wait`. Wait for the dispatch completion notification or use `orca terminal wait --for exit` for a terminal-backed worker that closes on completion.

When interpolating C# source into a Python-generated smoke harness, avoid nesting Python f-strings around C# interpolated strings; use a literal template instead.

Offline Collections frame capture must redirect `RimWorld.QuickSearchWidget.OnGUI(Rect, Action, Action)`; the type is not in `Verse` and Waylith does not use a longer search-widget overload.

The temporary ILSpy install is not on PATH. Invoke `$env:TEMP/rw-collections-tools/ilspycmd.cmd` directly when that install is present.

For the offline Harmony smoke test, `UIRoot_Entry.UIRootUpdate` is declared in `Verse`. Constructing `CollectionsWindow` outside the game requires setting an isolated `CollectionProfile` first; Unity stubs do not provide a save-data path.

The offline Mods header smoke harness does not need a Steamworks reference; adding `Steamworks.NET.dll` from the Waylith install root fails because that file is not there.

In the installed Waylith assembly the Workshop link helper is `Verse.SteamUtility`, not `Verse.Steam.SteamUtility`.

In the offline collection-menu smoke harness, use `MethodBase[]` when patching both methods and constructors. `PlayOneShotOnCamera` takes `(SoundDef, Map)` in the installed assembly, including the optional map argument.

In the offline collection lookup smoke harness, `Widgets.TextField` takes a fourth `Regex` parameter. Capture `Text.Font` reads and writes in the harness to avoid initializing game fonts without Unity assets.

Hashline patch anchors must be displayed in a targeted read; folded lines in edit previews are not usable anchors.

For offline UI smoke tests, patch drawing helpers before their callers so the JIT cannot inline unpatched helpers that initialize Verse fonts.
