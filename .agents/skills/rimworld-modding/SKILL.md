---
name: rimworld-modding
description: Write, fix, or review RimWorld mod C# code and XML Defs against the actual API of the user's installed game instead of the model's memory. Use when the task involves RimWorld modding, Verse/RimWorld C# types, Harmony patches, ThingDef/JobDef XML, "mod not loading", "method not found" mod errors, forking or patching an existing mod, or building a RimWorld mod. Trigger on phrases like "写RimWorld 模组", "改模组", "加个 Def", "改别人的模组", "fork 模组", "RimWorld 模组开发", "模组编译报错", "模组不加载", "模组报找不到类型", "Harmony patch", "Harmony 补丁", "版本守卫", "1.5 / 1.6 兼容", "Verse API", "RimWorld API 签名", "查 RimWorld API", "写个 RimWorld 模组", "这个模组怎么改", "RimWorld 模组开发", "添加 Def", "RimWorld 报错".
---

# RimWorld Modding (measured against 1.5.4409)

**The assemblies on disk are exact.** There is no such thing as "the API can't be found" — every
signature can be extracted from a local assembly.

## Before anything else: check the environment

This skill reads **your actual RimWorld install**. Without it there is nothing to work from, so
run this first — it reports every missing prerequisite in one pass rather than one per attempt:

```bash
./tools/rwapi.sh doctor
```

```
=== rimworld-modding environment check ===
  [ok]      dotnet        /usr/local/share/dotnet/dotnet (10.0.300)
  [ok]      game assembly .../RimWorld.app/Contents/Resources/Data/Managed/Assembly-CSharp.dll
  [ok]      ref assembly  .../krafs.rimworld.ref/1.5.4104/ref/net472/Assembly-CSharp.dll
  [ok]      extractor     built
  [ok]      ilspycmd      found (decomp.sh will work)
```

**If something is `[MISSING]`, tell the user what to install and stop.** Do not fall back to
recalled API knowledge — writing plausible-but-nonexistent RimWorld calls is the exact failure
this skill exists to prevent, and guessing is worse than saying "I need your game install first".

| Missing | What to do |
|---|---|
| `dotnet` | Install the .NET SDK, or set `RW_DOTNET=/path/to/dotnet` |
| `RimWorld` | Set `RW_RIMWORLD` to the install dir (see the per-platform paths below) |
| `Krafs.Rimworld.Ref` | Fetch the NuGet package (1.5.x for a 1.5 install) |
| `ilspycmd` | `dotnet tool install -g ilspycmd` — only needed for `decomp.sh`; `rwapi.sh` works without it |

### First run generates the corpus

`api/` is not shipped (it is72 MB of machine-specific output). Generate it once:

```bash
./tools/rwapi.sh rebuild     # ~30s
```

Until that runs, `rwapi.sh find` and `type` have nothing to search. The tool compiles its own
extractor on first use, so no setup beyond `doctor` passing.

---

## Rule 0 — `rwapi` not finding something does NOT mean it is absent

This is the single most expensive mistake you can make here, so it goes first.

`rwapi` exports **only public and protected members**. Harmony patches routinely target
**private** methods — that is normal, not exceptional. So:

```bash
./tools/rwapi.sh find CostToMoveIntoCell      # may report "0 types matched"
./tools/decomp.sh patchable <dll> Verse.AI.Pawn_PathFollower CostToMoveIntoCell
# ✅ found 2 overloads:
#    594: private float CostToMoveIntoCell(IntVec3 c)
#    599: private static float CostToMoveIntoCell(Pawn pawn, IntVec3 c)
```

**Worked example of the failure this prevents:** `rwapi` reported that
`Verse.AI.Pawn_PathFollower.CostToMoveIntoCell` did not exist in 1.5, and a conclusion was drawn
that the mod being ported could not work on 1.5. It was `private static`, present, with a signature
identical to 1.6. The mod ported with zero changes to that patch. Had the port been abandoned,
the whole effort would have been abandoned over a phantom blocker.

**So: before concluding "this API doesn't exist / this can't be ported", check the members with
`decomp.sh` first.** A false negative from `rwapi` is the only way this knowledge base can actively
mislead you.

`decomp.sh` needs the dotnet global tool:
```bash
/usr/local/share/dotnet/dotnet tool install -g ilspycmd
```

| `decomp.sh` command | purpose |
|---|---|
| `type <dll> <Type>` | full decompiled source of a type, including private members |
| `patchable <dll> <Type> <Method>` | health-check a Harmony patch target; lists every overload |
| `find <dll> <keyword>` | grep across the decompiled source of the whole assembly |

`decomp.sh` also works on mod DLLs — use it to diff a mod's old build against its current source.

Knowledge base location: the directory containing this `SKILL.md`. See `README.md` for setup (`RW_GAME_DLL` / `RW_REF_DLL` / `RW_MODS_DIR` / `RW_DOTNET`).

> The signature and version facts below were measured on **RimWorld 1.5.4409 rev1090**. The *conclusions* are portable; the *numbers* are one install's sampling. If the user's game is a different version, re-run `./tools/rwapi.sh diff` and treat any version-specific name in this file as a hypothesis to verify, not a fact.

## Three hard rules

### 1. Never write an API call from memory

Every time you write a `Verse.*` / `RimWorld.*` type, method, or field access, **look up the signature first, then write it.**

```bash
cd <this skill directory>
./tools/rwapi.sh find GrowthSeason        # search the API
./tools/rwapi.sh type Verse.Pawn             # print the full signature (with parameter names)
./tools/rwapi.sh game-only find Mutant       # cross-check against the game assembly (ref has known defects)
./tools/rwapi.sh --dll <some.dll> find X     # inspect any other assembly, including a mod's own DLL
```

**When `rwapi` finds nothing, switch to `decomp.sh` before concluding it does not exist.** See Rule 0.

### 2. Compile after editing C#. Never say "it should compile."

```bash
./tools/verify-csharp.sh --list                    # see what is buildable
./tools/verify-csharp.sh --project <path.csproj>   # verify (argument required)
```

"This should compile" is the single most common failure mode. The compiler does not lie. Make it talk.

### 3. Signatures come from ref, behaviour comes from the game DLL

The csproj compiles against `Krafs.Rimworld.Ref 1.5.4104`; what actually runs is the game's own assembly. They differ.

**The most common trap** — in 1.5.4409 the mutant API gained a `PlayerControlled` suffix while ref still has the old names, so **writing against ref fails to compile**:

| Wrong (ref) | Right (game) |
|---|---|
| `MapPawns.ColonyMutants` | `MapPawns.ColonyMutantsPlayerControlled` |
| `MapPawns.SpawnedColonyMutants` | `MapPawns.SpawnedColonyMutantsPlayerControlled` |
| `PawnsFinder.AllMaps_ColonyMutantsSpawned` | `PawnsFinder.AllMaps_ColonyMutantsSpawnedPlayerControlled` |
| `MutantDef.showOnColonistBar` | removed in the game |

Live list: `./tools/rwapi.sh diff`. Those specific renames arrived in 1.5.4409 — an earlier 1.5 patch may not have them. The general rule stands regardless: **verify against the game assembly, because the compile reference and the runtime can disagree.**

## Environment facts (do not re-investigate these)

| Item | Value |
|---|---|
| Target framework | **`net472`** (not .NET 8) |
| Build configuration | **`Release-1.5`** |
| Compile reference | NuGet `Krafs.Rimworld.Ref 1.5.4104` |
| Harmony | **2.3.3.0**, only from NuGet `lib.harmony/2.3.3`, with `ExcludeAssets="runtime"`. ⚠️ `Mods/` contains many conflicting copies of `0Harmony.dll` — **never copy from there** |
| Game / ref paths | resolved from `RW_GAME_DLL` / `RW_REF_DLL` — see `README.md` |
| Managed directory | Windows `RimWorldWin64_Data/Managed/`, macOS `<RimWorld>.app/Contents/Resources/Data/Managed/`, Linux `RimWorldLinux_Data/Managed/` |
| dotnet | `dotnet` on `PATH`; if missing, set `RW_DOTNET` to the full path |
| Assembly reading | `System.Reflection.Metadata` (no decompiler needed) |

**Measured on the reference machine (1.5.4409 rev1090), for orientation only — your install will differ:**

- **409 installed mods contained 162 copies of `0Harmony.dll` — 66 distinct binaries across 17 versions** (1.2.0.1 ~ 2.4.1.0). This is the reason the "never copy from `Mods/`" rule above is absolute. *How many copies you have is irrelevant; that they conflict is the point.*
- Forked projects in the wild often carry pre-existing breakage in their build setup. Run `./tools/verify-csharp.sh --list` and compile before assuming a failure is yours.

## Task routing

| Task | Read first |
|---|---|
| **Modify / fork an installed mod** | `guides/forking-mods.md` ← **read this first**; the csproj `HintPath` usually points at the original author's machine |
| Write a new mod | `guides/new-mod-template.md` |
| Change existing C# | `guides/version-guards.md` |
| Learn how an API is used | `guides/real-mod-usage.md` (path pointers, not code excerpts) |
| Build / compile errors | the error attribution table in `reference/build-and-verify.md` |
| Look up a signature | just run `./tools/rwapi.sh` — no doc reading required |

## Common failures, quick lookup

**Whole batches of `Verse` / `HarmonyLib` types not found** → do not suspect the API version; 99% of the time the csproj `HintPath` points at someone else's machine. See `guides/forking-mods.md`.

**A Harmony patch that "cannot possibly work" on this game version** → you probably only checked with `rwapi`. Confirm with `./tools/decomp.sh patchable <dll> <Type> <Method>` before writing it off. See Rule 0.

**`CS0161: not all code paths return a value`** → the `#if` version guard has no fallback branch. Add `#error` or `throw` before `#endif`.

**`CS1061` / `CS0117` member does not exist** → version difference. Re-check the real signature with `./tools/rwapi.sh game-only find <keyword>`.

**`MSB3191: Unable to create directory`** → `OutputPath` points at a path that does not exist (common in forks).

## APIs that must be guarded across 1.5 / 1.6 (measured)

| API | 1.5 | 1.6 |
|---|---|---|
| `Map.Tile` | `int` | `PlanetTile` (needs `.tileId`) |
| `WorldTile` biome | `.biome` | `.PrimaryBiome` |
| `Thing.PostDeSpawn` | `(Map)` | `(Map, DestroyMode)` |
| `Game.ClearCaches()` | absent | present |
| `Caravan.RecacheInventory` | absent | present |
| `StatDefOf.Wildness` | absent | present |
| `RegionGrid` room list | `List<Room> allRooms` | `IReadOnlyList<Room> AllRooms` |
| `Verse.AI.PathFinder` | in `Verse.AI` | moved to `Verse`, `FindPath`→`FindPathNow` |
| Vanilla method arity | 3 parameters | 9 parameters (Odyssey added Precept/Style) |

> The 1.6 column is here to explain *why* guarding is mandatory. **Do not copy it into a 1.5 branch.**

**Guard skeleton (copy this)**:
```csharp
#if RIMWORLD_1_5
    return map.Tile;
#elif RIMWORLD_1_6
    return map.Tile.tileId;
#else
#error Unknown RimWorld version — add a branch
#endif
```

The `#else` fallback is **deliberate**: it turns "added a new game version and forgot a branch" into a compile-time error. The `RIMWORLD_1_5` side is frequently "the API does not exist" rather than "the old spelling", so a complete `#if/#elif` partition is mandatory — `#if RIMWORLD_1_6` alone is not enough.

## 5 type names that do not exist (do not write them)

| Easy to get wrong | Real path in 1.5 |
|---|---|
| `Verse.GameComponentUpdate` | `GameComponent.GameComponentUpdate()` is a **method**, not a type |
| `Verse.PathFinder` | `Verse.AI.PathFinder` |
| `RimWorld.RecipeDef` | `Verse.RecipeDef` |
| `RimWorld.WorldObject` | `RimWorld.Planet.WorldObject` |
| `Verse.Tile` | does not exist (the closest is `Verse.TileDef`) |

## Writing a new mod

**Do not put your code inside a third-party vendor directory** (e.g. a vendored `RIMAPI/`, which is a GPL-3.0 fork). Create a standalone project, copy an existing csproj template, and keep `ExcludeAssets="runtime"`.

**Settle the GPL question first**: linking `RIMAPI.dll` means your mod is GPL-3.0. If you need to stay closed-source, go through the REST API instead.

## Best reference mods to read

Compiled, running, and more accurate than any documentation. Paths are relative to the user's `Mods/` directory, and depend on which mods are installed:

- `Mods/Pick Up And Haul/Source/` — the complete 1.5 reference for JobDriver / Toil / reachability
- `Mods/RIMAPI/Source/RIMAPI/RimworldRestApi/Helpers/` — 20+ version guards, plus Pawn/map/combat-state read expressions

## Maintenance

After a game update, `api/` is entirely stale. Rebuild with `./tools/rwapi.sh rebuild`, then update the version statement in `README.md` and the diff tables in `guides/version-guards.md`.
