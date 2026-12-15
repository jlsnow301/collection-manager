---
name: rimworld-modding-local
description: Project-specific guidance for developing and verifying the RimWorld mod in this repository.
---

# RimWorld Modding

This project targets RimWorld 1.7 (Waylith). Use the installed 1.7 assemblies as the source of truth for game APIs and Harmony targets; verify older examples against them before reuse.

## Windows API preflight

Use Windows PowerShell (`powershell -NoProfile`) for installation and API probes; `pwsh` may be absent. From Bash, single-quote the entire `-Command` script. Build paths inside PowerShell with `Join-Path ${env:ProgramFiles(x86)} "Steam/steamapps/common/RimWorld"`. Pass paths and Steam library search patterns as variables so the shell cannot reinterpret spaces or regex pipes.

Run an LF-normalized copy of `rwapi.sh` beside its extractor with `HOME` set and `RW_GAME_DLL` pointing to Waylith’s install-root `Assembly-CSharp.dll`. Check that `doctor` identifies that DLL and the extractor. Invoke the installed `ilspycmd.cmd` via PowerShell or Python. Specify a NuGet source when fetching tools. For offline patch smoke tests, use a temporary `net10.0` console project, not `dotnet run --file`, to avoid NativeAOT and linker package restores.

## Integrated verification handoff

Build Release against the game reference declared in `Source/Collections.csproj` before accepting an installed-API smoke result. In the handoff, distinguish that compile result from the installed Waylith API check (assembly version, declaring type, and signature). A permissive harness shim does not establish either contract.

For offline replays, record which game-owned state the fixture supplies and which native behavior it replaces. For the Mods-page Workshop scope, seed `WorkshopItems.subbedItems` with `WorkshopItem_Mod` entries whose IDs and roots match the mod rows, then call `ModLister.RebuildModList` with the production postfix active. Seeding mod rows alone does not exercise Workshop identity.

Record first-pass failures caused by an API-reference mismatch or missing fixture state separately from product defects. At the next audit, count recurrences in those two categories across five terminal slices; report how many slices were observed if fewer are available.

## Harmony verification

For every new or changed patch, confirm the declaring type and exact parameter list against the installed build. Follow forwarded types to their defining DLL.

Before running an offline patch smoke test, list the distinct expected targets from the current mod source, identified by declaring type, method, and parameter types. Expand multi-target patches such as `TargetMethods()` and include only targets in the smoke test’s stated scope. Compare that list with the targets Harmony reports for the mod’s patch owner, excluding harness patches. Report missing and unexpected targets, not just totals. Record first-pass discrepancies caused solely by stale expectations separately from missing patches, and count recurrences at the next ledger-backed audit.

For offline smoke tests, use a .NET 10-compatible Harmony runtime and record the version and path of the loaded `0Harmony` assembly. Verify the harness by applying an intended target with method locals when one is in scope; Harmony 2.3.3’s backend can fail on such methods under .NET 10. Report runtime incompatibility as a blocked harness, not a failed mod patch. Once the harness works, apply the patch set offline and report applied versus expected targets separately from in-game behavior.

## Installation and live UI checks

If Waylith is running, wait for it to close normally before replacing the mod DLL. Compare the installed DLL hash with the verified Release artifact. For install-only work, stop there and report that the game was not launched.

For an authorized live check, inspect the window stack from `MainMenuOnGUI`. For an isolated run, pass a unique absolute path to `-logFile` and require fresh output at that exact path before accepting log evidence; `-savedatafolder` alone does not isolate the log. For other runs, read `<profile>/Logs/Player.log`. Before capture, reacquire the game window and confirm it is on the requested display and has a nonzero client rectangle.

## References

- [Offline verification](references/offline-verification.md): read before setting up an isolated build, probing installed APIs, or writing an offline UI harness.
