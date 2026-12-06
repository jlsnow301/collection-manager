---
name: rimworld-modding-local
description: Project-specific guidance for developing and verifying the RimWorld mod in this repository.
---

# RimWorld Modding

This project targets RimWorld 1.7 (Waylith). Use the installed 1.7 assemblies as the source of truth for game APIs and Harmony targets; verify older examples against them before reuse.

## Windows API preflight

Run an LF-normalized copy of `rwapi.sh` beside its extractor with `HOME` set and `RW_GAME_DLL` pointing to Waylith’s install-root `Assembly-CSharp.dll`. Check that `doctor` identifies that DLL and the extractor. Invoke the installed `ilspycmd.cmd` via PowerShell or Python. Specify a NuGet source when fetching tools. For offline patch smoke tests, use a temporary `net10.0` console project, not `dotnet run --file`, to avoid NativeAOT and linker package restores.

## Harmony verification

For every new or changed patch, confirm the declaring type and exact parameter list against the installed build. Follow forwarded types to their defining DLL. Apply the patch set offline and verify that every expected target received its intended patch. Report applied versus expected targets separately from in-game behavior.

## Installation and live UI checks

If Waylith is running, wait for it to close normally before replacing the mod DLL. Compare the installed DLL hash with the verified Release artifact. For install-only work, stop there and report that the game was not launched.

For an authorized live check, inspect the window stack from `MainMenuOnGUI` and read `<profile>/Logs/Player.log`. Before capture, reacquire the game window and confirm it is on the requested display and has a nonzero client rectangle.
