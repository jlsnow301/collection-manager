---
name: rimworld-modding-local
description: Project-specific guidance for developing and verifying the RimWorld mod in this repository.
---

# RimWorld Modding

This project targets RimWorld 1.7 (Waylith). Use the installed 1.7 assemblies as the source of truth for game APIs and Harmony targets; verify older examples against them before reuse.

## Windows API preflight

Run an LF-normalized copy of `rwapi.sh` beside its extractor with `HOME` set and `RW_GAME_DLL` pointing to Waylith’s install-root `Assembly-CSharp.dll`. Check that `doctor` identifies that DLL and the extractor. Invoke the installed `ilspycmd.cmd` via PowerShell or Python. Specify a NuGet source when fetching tools. For offline patch smoke tests, use a temporary `net10.0` console project, not `dotnet run --file`, to avoid NativeAOT and linker package restores.

## Harmony verification

For every new or changed patch, confirm the declaring type and exact parameter list against the installed build. Follow forwarded types to their defining DLL.

For offline smoke tests, use a .NET 10-compatible Harmony runtime and record the version and path of the loaded `0Harmony` assembly. Verify the harness by applying an intended target with method locals when one is in scope; Harmony 2.3.3’s backend can fail on such methods under .NET 10. Report runtime incompatibility as a blocked harness, not a failed mod patch. Once the harness works, apply the patch set offline and report applied versus expected targets separately from in-game behavior.

## Installation and live UI checks

If Waylith is running, wait for it to close normally before replacing the mod DLL. Compare the installed DLL hash with the verified Release artifact. For install-only work, stop there and report that the game was not launched.

For an authorized live check, inspect the window stack from `MainMenuOnGUI`. For an isolated run, pass a unique absolute path to `-logFile` and require fresh output at that exact path before accepting log evidence; `-savedatafolder` alone does not isolate the log. For other runs, read `<profile>/Logs/Player.log`. Before capture, reacquire the game window and confirm it is on the requested display and has a nonzero client rectangle.
