When opening the repo in Explorer from Bash via PowerShell, `\"` is not a PowerShell quote escape. Pass the resolved path directly to `Start-Process -ArgumentList` when it has no spaces.

Do not source the normalized script through `/dev/fd`: it locates the extractor relative to `BASH_SOURCE`. For Steam library discovery on Windows, use Python `winreg` and parse `libraryfolders.vdf` rather than embedding a quoted regex in PowerShell from Bash.

Do not run the checked-in CRLF `rwapi.sh` directly from Bash on Windows; it fails before `doctor` with `$'\r': command not found`. Use the LF copy beside the extractor as prescribed by the local modding skill, or invoke the built `rwapi.dll` against the installed Waylith assembly.

Use Bash syntax for temporary artifact paths when running `dotnet test` through Bash on Windows. `$env:TEMP` is PowerShell syntax; Bash can use `${TEMP:-${TMPDIR:-/tmp}}`.

For out-of-tree verification projects that compile `Source/**/*.cs`, exclude `Source/obj` and `Source/bin` explicitly so generated attributes are not compiled twice. Compile against the repo's game reference as well as checking installed Waylith signatures; the older reference requires a `List<FloatMenuOption>` for the `FloatMenu` constructor.

`Source/Collections.csproj` sets its own `OutputPath`. To isolate a verification build, pass an explicit temporary `-p:OutputPath=...`; `--artifacts-path` alone can still emit into `Assemblies/`.

For the offline Mods-page smoke, seed the installed Waylith `WorkshopItems.subbedItems` cache with `WorkshopItem_Mod` IDs and matching roots, then call `ModLister.RebuildModList` with the production postfix active. Seeding only `ModLister` rows leaves Workshop identity unknown and hides Workshop rows in filtered scope.

`dotnet tool install ilspycmd --tool-path` produced a `.cmd` shim on this Windows SDK rather than an `.exe`. Invoke it through Python `subprocess` or PowerShell; non-ASCII decompiler output can use the Windows code page.

`Page_ModsConfig.DoBottomButtons` shares its name with an inherited `Page` method. Runtime probes using reflection need `BindingFlags.DeclaredOnly` or the exact `Rect` parameter list.

Windows can keep a game-loaded mod DLL locked briefly after `taskkill` reports success. When relaunching an isolated smoke test, wait on the process handle before replacing its DLLs.

Windows can block deletion of the Mnemopi SQLite files while omp has them open (`WinError 32`). Close the sessions holding those files before clearing the memories directory.

On this dual-monitor setup, Waylith started on the primary display despite `-monitor 2`. Use DPI-aware `SetWindowPos` with the left display’s bounds, then confirm placement with `Screen.FromHandle`.

Avoid WQL quoting through nested Bash and PowerShell for one process: query `Win32_Process` and filter the known PID with `Where-Object ProcessId -eq`.

Hashline range replacement can reject a valid patch when the final body line matches the next original line (for example, `return;` in two different guards). Replace the enclosing declaration instead.

Inspect forwarded Steamworks types directly in the installed `com.rlabrecque.steamworks.net.dll`; ILSpy cannot decompile them from `Assembly-CSharp.dll`.

PowerShell display probes can return no text when `exit 0` runs before the formatter flushes. Emit explicit strings for screen bounds and process counts.

Waylith declares `SteamUtility` in `Verse`, not `Verse.Steam`; use `Verse.SteamUtility` when decompiling Workshop link behavior.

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

In the offline collection-menu smoke harness, use `MethodBase[]` when patching both methods and constructors. `PlayOneShotOnCamera` takes `(SoundDef, Map)` in the installed assembly, including the optional map argument.

In the offline collection lookup smoke harness, `Widgets.TextField` takes a fourth `Regex` parameter. Capture `Text.Font` reads and writes in the harness to avoid initializing game fonts without Unity assets.

For offline UI smoke tests, patch drawing helpers before their callers so the JIT cannot inline unpatched helpers that initialize Verse fonts.

Orca orchestration uses `inbox` or the wake's `check` command, not `mail`. `worker-show` accepts `--dispatch` without `--run`. For `history://` transcript detail, use `omit`, not `none`.

The RimWorld API extractor takes `type <dll> <full type name>`; passing `--dll` before the command does not select an assembly.

The installed Mods page type is `RimWorld.Page_ModsConfig`, not `Verse.Page_ModsConfig`.

For C# interpolated raw JSON test fixtures, use `$$"""` with single literal JSON braces and double braces around interpolated expressions. Leaving doubled literal braces under `$"""` fails with CS9006.

Synthetic PNG headers in banner tests need the eight-byte PNG signature. Without it, a valid-header assertion fails and the oversized-dimension case never reaches the dimension check.
