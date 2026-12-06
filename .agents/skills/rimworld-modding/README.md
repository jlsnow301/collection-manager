# rimworld-modding

[English](README.md) | [简体中文](README.zh-CN.md)

A RimWorld modding knowledge base + toolchain for AI agents. **Stops models from inventing APIs from memory.**

RimWorld modding has a specific problem: the game API has no official documentation, so a model can only guess from whatever it happens to have memorized from training data. That produces code which looks entirely plausible but does not exist — a made-up `Map.Tile.biome`, a wrong parameter order for `GrowthSeasonNow`. This project turns **the assemblies from a real RimWorld install** into a grep-exact source of API truth, so "look up the signature" becomes a single command.

[![skills.sh](https://skills.sh/b/zyphraxns/rimworld-modding)](https://skills.sh/zyphraxns/rimworld-modding)

## Install

```bash
npx skills add zyphraxns/rimworld-modding
```

## Why this is not just documentation

Documentation does not load itself. If an agent does not read it, it might as well not exist. So there are three layers:

| Layer | Purpose |
|---|---|
| `SKILL.md` | Entry point. The Skill mechanism auto-loads it on task match — the only place where you can *enforce* a rule on the agent |
| `guides/` + `reference/` | The knowledge body. Carries what scripts cannot look up: version traps, build pitfalls, performance constraints |
| `tools/` + `api/` | Mechanical guarantees. Signatures are extracted from assemblies, compilation is enforced by script |

## Quick start

```bash
# 0. Check prerequisites (one pass, lists everything missing)
./tools/rwapi.sh doctor

# 1. Generate the API corpus (required on first run, ~30s)
./tools/rwapi.sh rebuild

# 2. Look up API signatures
./tools/rwapi.sh find GrowthSeason        # fuzzy search
./tools/rwapi.sh type Verse.Pawn             # full signature, with parameter names
./tools/rwapi.sh game-only find Mutant       # cross-check against the game assembly (ref has known defects)

# 3. Verify compilation
./tools/verify-csharp.sh --list                    # list csproj files found on this machine
./tools/verify-csharp.sh --project <path.csproj>   # verify
```

## Configuration

Nothing here is hardcoded to a particular machine. Point the tools at your install with environment variables:

| Variable | Meaning | Default if unset |
|---|---|---|
| `RW_GAME_DLL` | Path to the game's `Assembly-CSharp.dll` | auto-detected from `RW_RIMWORLD`, then from the default Steam/GOG paths for your platform |
| `RW_REF_DLL` | Path to the `Krafs.Rimworld.Ref` package's `Assembly-CSharp.dll` | auto-detected from your NuGet package cache |
| `RW_MODS_DIR` | Your `Mods/` directory | derived from `RW_GAME_DLL` |
| `RW_DOTNET` | `dotnet` executable | `dotnet` on `PATH` |

To find the game assembly, note that the managed directory is platform-specific:

| Platform | Managed directory |
|---|---|
| Windows | `<RimWorldInstall>/RimWorldWin64_Data/Managed/` |
| macOS | `<RimWorldInstall>/RimWorld.app/Contents/Resources/Data/Managed/` |
| Linux | `<RimWorldInstall>/RimWorldLinux_Data/Managed/` |

**On macOS the game lives inside a `.app` bundle.** A common trip-up: the assemblies are *not* next to the executable — they are buried in `Contents/Resources/Data/Managed/`, while `Mods/` is at the top level of the bundle. So the two paths you need look like this:

```bash
export RW_RIMWORLD="<path to your RimWorld install>"
# macOS:   $RW_RIMWORLD            = /Applications/RimWorld.app
# Windows: $RW_RIMWORLD            = C:\Program Files\RimWorld
# Linux:   $RW_RIMWORLD            = ~/.local/share/RimWorld
export RW_GAME_DLL="$RW_RIMWORLD/Contents/Resources/Data/Managed/Assembly-CSharp.dll"   # macOS
./tools/rwapi.sh rebuild
```

If `dotnet` is not on your `PATH`, set `RW_DOTNET` to the full path. Common install locations:

| Platform | Typical `dotnet` path | How it usually got there |
|---|---|---|
| macOS | `/usr/local/share/dotnet/dotnet` | official installer / Homebrew |
| Windows | `C:\Program Files\dotnet\dotnet.exe` | official installer |
| Linux | `/usr/share/dotnet/dotnet` or `~/.dotnet/dotnet` | distribution package or `dotnet-install.sh` |

Some installations add `dotnet` to `PATH` via a system-wide profile rather than your shell profile, which means it works in an interactive terminal but not in a stripped-down non-interactive shell. If a tool reports that it cannot find `dotnet`, pass the full path via `RW_DOTNET` rather than trying to fix your shell.

**Other versions work too.** Point `RW_GAME_DLL` / `RW_REF_DLL` at your own assemblies and re-run `rebuild`. The diff tables in `guides/version-guards.md` were measured against 1.5/1.6 — if you are on a different version, re-run `./tools/rwapi.sh diff` to regenerate them.

## What the numbers in this repo were measured against

All measured data quoted in these docs comes from one machine: **RimWorld 1.5.4409 rev1090** (GOG, macOS) with the **.NET SDK**, targeting **`net472`**.

- Treat every version number, type count, and diff count here as a **data point from that one install**, not a property of RimWorld. Yours will differ.
- Treat the *conclusions* drawn from that data as the portable part. The conclusions generalize; the specific numbers are illustration.
- Anything version-specific is called out inline. Where a statement only holds for some 1.5 patch levels, it says so.
- Re-run the tools against your own install to get your own numbers. That is the whole point of the toolchain.

## Layout

```
SKILL.md                      entry point
README.md                     this file
README.zh-CN.md               Chinese translation
api/                          DERIVED DATA — not committed, run `rebuild` to generate
  ref/INDEX.md                type index for the compile reference (grep target)
  ref/types/*.md              one file per type
  game/                       same for the game assembly (runtime truth)
guides/
  version-guards.md           1.5/1.6 differences + guard templates
  real-mod-usage.md           real-mod API usage (path pointers, not code excerpts)
  new-mod-template.md         project template for a new mod
  forking-mods.md             pitfalls when forking someone else's mod
reference/
  build-and-verify.md         general build knowledge + error attribution table
  ref-vs-game-diff.txt        compile-reference vs game differences (generated locally)
tools/
  rwapi.sh                    API query entry point
  verify-csharp.sh            compile verification
  rwapi/                      extractor source (C#, net10.0)
```

## Why `api/` is not committed

It is mechanically derived by `rwapi dump` from your local DLLs, and every generated file hardcodes the absolute path it was produced from. Committing 72 MB of it adds zero information.

Anyone who clones this and runs `./tools/rwapi.sh rebuild` generates their own copy — same logic as `Cargo.lock`.

## Two sources of truth

| | Compile reference (ref) | Runtime truth (game) |
|---|---|---|
| What it is | NuGet `Krafs.Rimworld.Ref 1.5.4104` | the real assembly from your game install |
| Role | **the signature that compiles** | **what actually runs** — this is what ships in `Mods/` |

They differ. The exact count is a per-install measurement — run `./tools/rwapi.sh diff` for the current list — but the *shape* of the difference is stable across 1.5: the compile reference lags the game, so members that the game renamed or removed are still present in the reference and will happily compile while failing at runtime.

One example that has bitten people on 1.5.4409 — the mutant API gained a `PlayerControlled` suffix:

| What ref gives you (wrong) | What the game actually has (right) |
|---|---|
| `MapPawns.ColonyMutants` | `MapPawns.ColonyMutantsPlayerControlled` |
| `MapPawns.SpawnedColonyMutants` | `MapPawns.SpawnedColonyMutantsPlayerControlled` |
| `PawnsFinder.AllMaps_ColonyMutantsSpawned` | `PawnsFinder.AllMaps_ColonyMutantsSpawnedPlayerControlled` |
| `MutantDef.showOnColonistBar` | removed in the game |

> Writing against ref here means **the build fails**. Run `./tools/rwapi.sh diff` for the live list; do not trust the counts printed in this file.

Whether these specific renames exist depends on your game version — the `PlayerControlled` suffix arrived in 1.5.4409, so an earlier 1.5 patch may still use the unsuffixed names. The *practice* is version-independent: the compile reference and the runtime can disagree, so verify anything suspicious against the game assembly with `./tools/rwapi.sh game-only find <keyword>`.

## Prerequisites

Run `./tools/rwapi.sh doctor` first. It checks the .NET SDK, the RimWorld install, the
`Krafs.Rimworld.Ref` package and the extractor build in one pass, and prints the exact
environment variable to set for whatever is missing. `verify-csharp.sh` and `decomp.sh`
point at it too, so if anything misbehaves, start there.

## Environment notes

- **Target framework is `net472`** (not .NET 8). Build configuration is typically **`Release-1.5`**.
- **Harmony: reference the NuGet package, version 2.3.3.0** — `lib.harmony/2.3.3/lib/net472/0Harmony.dll`. Use `ExcludeAssets="runtime"` so you never ship it.
- **Never copy `0Harmony.dll` out of `Mods/`.** Every installed mod bundles its own, and the versions drift. In the surveyed install described above, 409 installed mods contained 162 copies of `0Harmony.dll` — 66 distinct binaries across 17 versions, spanning 1.2.0.1 to 2.4.1.0. *Your install will differ; the chaos is the point.* Sorting them by filename gives you one arbitrary version among seventeen. Use NuGet.
- Game assemblies are read with `System.Reflection.Metadata`, which is part of the base class library. No decompiler needed.
- Assembly filenames are case-sensitive on Linux and Windows even when they appear to work on macOS. A `HintPath` that resolves on a Mac will fail immediately on Linux.

## License

MIT (see `LICENSE`).

`guides/real-mod-usage.md` originally contained 28 excerpts of third-party mod source, two of which (`RIMAPI` and `RT Solar Flare Shield`) are **GPL-3.0** — keeping those excerpts would have made this repository a GPL derivative work. They have all been rewritten as path pointers.

The irreplaceable value of an excerpt is showing how an API is actually *composed*, and that is fully conveyed by "go read that file at that line". The signatures themselves are generated mechanically into `api/`, so there is never a reason to copy them out of someone else's code.

## Gotchas hit while building this tool

Recorded in code comments, and kept here because they are all toolchain-level and will bite you again:

- **When filtering compiler-generated types in `System.Reflection.Metadata`, do not use `Contains('<')`** — it also kills generic signatures like `List<Pawn>`. The signatures of closure classes are `>d__` / `>b__` / `>c__DisplayClass`, not an arbitrary `<`. This bug once made the version-diff list report 12 entries instead of 25.
- **bash's `shift` + `"$@"` drops empty arguments.** So `rwapi.sh` always passes the DLL path explicitly rather than relying on "omit the argument and let the program infer the default".
- `CorHeader` has no `AssemblyVersion` field. Read the assembly version from `md.GetAssemblyDefinition().Version`.
- `MemberDefinitionHandle` lives in the `System.Reflection.Metadata` namespace, not `System.Reflection`.
- Scanning every mod directory with `find` will time out. Use `-maxdepth` and skip `obj/` and `packages/`.

## Maintenance

After a game update, `api/` goes stale. Rebuild:

```bash
./tools/rwapi.sh rebuild      # re-export both API corpora
./tools/rwapi.sh diff         # regenerate the difference list
```

If the version number changed, update the version statement at the top of this file and the diff tables in `guides/version-guards.md`.
