When opening the repo in Explorer from Bash via PowerShell, `\"` is not a PowerShell quote escape. Pass the resolved path directly to `Start-Process -ArgumentList` when it has no spaces.

The installed `rimworld-modding` shell scripts use CRLF on Windows. Running `rwapi.sh` directly in Bash fails on `pipefail` and function declarations; run a line-ending-normalized copy beside the extractor.

Do not source the normalized script through `/dev/fd`: it locates the extractor relative to `BASH_SOURCE`. For Steam library discovery on Windows, use Python `winreg` and parse `libraryfolders.vdf` rather than embedding a quoted regex in PowerShell from Bash.

The normalized `rwapi.sh doctor` still needs `HOME` set on the Windows runner; otherwise its game, NuGet, and ilspycmd probes abort.

RimWorld 1.7 Waylith ships `Assembly-CSharp.dll` at the install root, not under Unity’s `RimWorldWin64_Data/Managed`; set `RW_GAME_DLL` explicitly. The runner has no enabled NuGet source; pass an explicit source when fetching tools or packages.

`dotnet tool install ilspycmd --tool-path` produced a `.cmd` shim on this Windows SDK rather than an `.exe`. Invoke it through Python `subprocess` or PowerShell; non-ASCII decompiler output can use the Windows code page.

`Page_ModsConfig.DoBottomButtons` shares its name with an inherited `Page` method. Runtime probes using reflection need `BindingFlags.DeclaredOnly` or the exact `Rect` parameter list.

Windows can keep a game-loaded mod DLL locked briefly after `taskkill` reports success. When relaunching an isolated smoke test, wait on the process handle before replacing its DLLs.

Replacing the installed DLL atomically while Waylith has it loaded can fail with WinError 5 even when writing to that directory works. Close the game normally, wait for exit, then copy and compare hashes.

`LongEventHandler.ExecuteWhenFinished` from a startup constructor can run before the main-menu UI root exists. Run window-stack smoke checks from the first `MainMenuOnGUI` callback instead.

Windows can block deletion of the Mnemopi SQLite files while omp has them open (`WinError 32`). Close the sessions holding those files before clearing the memories directory.

RimWorld 1.7 Waylith writes `Player.log` inside the profile’s `Logs/` directory, not at the profile root.

On this dual-monitor setup, Waylith started on the primary display despite `-monitor 2`. Use DPI-aware `SetWindowPos` with the left display’s bounds, then confirm placement with `Screen.FromHandle`.

Avoid WQL quoting through nested Bash and PowerShell for one process: query `Win32_Process` and filter the known PID with `Where-Object ProcessId -eq`.

Hashline range replacement can reject a valid patch when the final body line matches the next original line (for example, `return;` in two different guards). Replace the enclosing declaration instead.

A previously valid Waylith window handle returned a zero-sized client rectangle during the smoke run. Re-acquire and validate the handle before capturing its client area.

Inspect forwarded Steamworks types directly in the installed `com.rlabrecque.steamworks.net.dll`; ILSpy cannot decompile them from `Assembly-CSharp.dll`.

Hashline block replacements use `PUT N*:` without an equals sign.

The installed 1.7 search widget is `RimWorld.QuickSearchWidget`, not `Verse.QuickSearchWidget`.

`dotnet run --file` attempts to restore NativeAOT and linker packages with this SDK. Use a temporary `net10.0` console project for an offline patch smoke test.

PowerShell display probes can return no text when `exit 0` runs before the formatter flushes. Emit explicit strings for screen bounds and process counts.

With `-savedatafolder`, Waylith can still write `Player.log` under the default profile’s `Logs/` directory. Pass an explicit `-logFile` for isolated smoke runs.

Waylith declares `SteamUtility` in `Verse`, not `Verse.Steam`; use `Verse.SteamUtility` when decompiling Workshop link behavior.

A C# primary constructor parameter is not an instance member. Expose the native page through an explicit member before accessing it from the nested details window.

For offline UI geometry checks, reference the installed `UnityStubs.dll`; Waylith defines `UnityEngine.Rect` there and does not ship `UnityEngine.CoreModule.dll`.

The NuGet Harmony 2.3.3 runtime cannot patch methods with locals on .NET 10: its MonoMod backend tries to instantiate abstract `LocalBuilder`. The project excludes that runtime asset; use a .NET 10-compatible Harmony build for offline patch smoke tests.

Detached windows must remain above the input-absorbing addon page after it regains focus. Keep the details at the normal dialog layer and move the owner to `GameUI` while details are open. Geometry probes should allow subpixel rounding at the desktop edges.

When widening the Addons transpiler’s replacement range, keep `instructions.ToList()` before locating or replacing the native blocks. Dropping it leaves the instruction list undefined.

Creating a Windows directory symlink returned `EPERM`. The existing `.claude/skills/ponytail-audit` link is a directory junction; use junctions for local skill links without elevation. Git traverses junctions as directories, so publish relative Git symlinks rather than copies of the skill files.
