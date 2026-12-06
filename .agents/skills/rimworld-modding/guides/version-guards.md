# 1.5 / 1.6 Version Guards

> The measurements below were taken on **1.5.4409**. This document records the real API differences between 1.5 and 1.6, plus the standard guard pattern.
> The 1.6 material is here only to explain *why* guarding is mandatory. **Do not copy it into a 1.5 branch.**

## Why guarding is mandatory: 7 confirmed differences

All of these come from diffing real dual-version (`1.5/` + `1.6/`) mod directories found in a surveyed `Mods/` folder, not from guesswork. The examples cite specific installed mods as evidence, but the differences themselves are properties of the game, not of those mods.

### ⭐ Difference 1: `Map.Tile` changed from `int` to `PlanetTile` (every bot hits this)

`Mods/RIMAPI/.../Helpers/MapHelper.cs:199`
```csharp
#if RIMWORLD_1_5
    return map.Tile;              // int
#elif RIMWORLD_1_6
    return map.Tile.tileId;       // PlanetTile wrapper
#endif
```

The matching biome accessor (`Helpers/TileHelper.cs:25` and `:66`):
```csharp
#if RIMWORLD_1_5
    Biome = tile.biome.defName;
    forageablePlantCount = tile.biome.forageability;
#elif RIMWORLD_1_6
    Biome = tile.PrimaryBiome.defName;
    forageablePlantCount = tile.PrimaryBiome.forageability;
#endif
```

### ⭐ Difference 2: overridden virtual method signatures changed

`Mods/RT Solar Flare Shield/v1.5/Source/CompRTSolarFlareShield.cs:54` vs the same line under `v1.6/`
```csharp
// 1.5
public override void PostDeSpawn(Map map)
// 1.6
public override void PostDeSpawn(Map map, DestroyMode _)
```
The override signature changed → compiling for 1.6 fails outright. The cleanest possible guard scenario.

### ⭐ Difference 3: vanilla method arity changed → Harmony Postfix must match verbatim

`Mods/1204502413(Autopsy)/1.5/Source/Autopsy/Patches/MakeRecipeProductsPatch.cs:15`
```csharp
// 1.5: 3 parameters
public static void Postfix(ref IEnumerable<Thing> __result, RecipeDef recipeDef, Pawn worker,
    List<Thing> ingredients)

// 1.6: 9 parameters
public static void Postfix(ref IEnumerable<Thing> __result, RecipeDef recipeDef, Pawn worker,
    List<Thing> ingredients, Thing dominantIngredient, IBillGiver billGiver,
    Precept_ThingStyle precept = null, ThingStyleDef style = null, int? overrideGraphicIndex = null)
```
**A Harmony Postfix parameter list must match the vanilla signature verbatim, or it throws `ArgumentException` at runtime.** This is the easiest guard to get wrong — both the parameter count and the default values can change.

### Difference 4: `PawnsFinder` methods renamed + spelling normalized

`Mods/2411722784/1.5/Source/RimDeed2/PawnTrader.cs:183` vs `1.6/`
```csharp
// 1.5
PawnsFinder.AllMapsCaravansAndTravelingTransportPods_Alive_FreeColonistsAndPrisoners
// 1.6
PawnsFinder.AllMapsCaravansAndTravellingTransporters_Alive_FreeColonistsAndPrisoners
```
`Traveling`→`Travelling` (British spelling) plus `TransportPods`→`Transporters` (a conceptual rename). **APIs of the "iterate over all interactable Pawns" kind were renamed in 1.6.**

Note: in **1.5.4409** specifically, this same group of members gained a `PlayerControlled` suffix (see the diff table in `README.md`) — 1.5 is not internally consistent here. On an earlier 1.5 patch the unsuffixed names are correct, which is exactly why you verify with the tools rather than trusting either document.

### Difference 5: APIs that simply do not exist in 1.5 (requires `#if/#elif`, not a one-way `#if RIMWORLD_1_6`)

`Mods/RIMAPI/.../Helpers/GamePlayHelper.cs:22`
```csharp
#if RIMWORLD_1_5
    // Game.ClearCaches(); not implimented in v1.5
#elif RIMWORLD_1_6
    Game.ClearCaches();
#endif
```
Same file `:34` (extra world-generation parameter) and `:49` (`startingTile` type):
```csharp
#if RIMWORLD_1_5
    initData.startingTile = tileId;                        // int
#elif RIMWORLD_1_6
    initData.startingTile = Find.WorldGrid[tileId].tile;   // PlanetTile
#endif
```

**This is the easiest kind of guard to write wrongly**: the `RIMWORLD_1_5` side is often "the API does not exist", not merely "the old spelling". So you must use a complete `#if / #elif / #endif` partition — **you cannot get away with only `#if RIMWORLD_1_6 ... #endif`**.

### Difference 6: reflection into private static fields (extremely fragile)

`Mods/2562732435/1.5/Source/UncappedWealthCurve.cs:13` vs `1.6/`
```csharp
typeof(StorytellerUtility).Field("PointsFactorForColonyMutantsCurve")   // 1.5
typeof(StorytellerUtility).Field("PointsFactorForColonySubhumanCurve") // 1.6
```
1.6 renamed the *mutants* concept to *subhuman*. **Reflecting on vanilla private members is extremely fragile — avoid it if there is any alternative.**

### Difference 7: XML field names changed too

`Mods/1201382956/v1.5/Defs/FactionDefs/Factions_Arcane.xml:18` uses `<settlementTexturePath>`, whereas v1.0 used `<expandingIconTexture>`. **When writing XML, trust the `v1.5/` directory** — do not copy from an older mod version.

## Standard guard skeleton (copy this)

```csharp
public static int GetMapTileId(Map map)
{
#if RIMWORLD_1_5
    return map.Tile;
#elif RIMWORLD_1_6
    return map.Tile.tileId;
#else
#error Unknown RimWorld version — add a branch
#endif
}
```

**The trailing `throw` / `#error` is deliberate.** After a `return` inside an `#if` block the compiler still requires every path to return a value; adding a fallback turns "new version, missing branch" into a **compile-time error** instead of a silent mistake. One real-world implementation uses `throw new Exception("Failed to get GetMapTileId for this rimworld version.");` — either is fine.

## Where to find guards in an existing project

Do not re-derive the 1.5/1.6 differences from scratch. Any mature mod that supports both versions already contains them, and they form a **field-tested catalogue of the real differences**. Search the mod's source for:

```
grep -rn "RIMWORLD_1_5" <mod>/Source/
```

Density hotspots in a large fork tend to be the map/til helpers and the gameplay helpers (8 guards each in the reference project measured here) plus the world and map services. `git log` is often more informative than the code: a commit like *"Restore 1.5 compilation"* lists, message by message, every API that had to change back — `PlanetTile`→`int`, `IntVec3 operator/`, `TryFindClosestEdgeCellTo`→`TryFindEdgeCellFromPositionAvoidingColony`, `FindPathNow`↔`FindPath`, `Quest.TicksUntilExpiry`, `StatDefOf.Wildness`, `Caravan.RecacheInventory`, `PlantUtility.GrowthSeasonNow`.

**That inventory is the best available catalogue of 1.5/1.6 differences.** Check it before adding a new guard, so you do not rediscover a difference the hard way.

## The mutant API: a version trap *within* 1.5

**This one is special, because 1.5 is not internally consistent with itself:**

| What `Krafs.Rimworld.Ref 1.5.4104` gives you | What the game 1.5.4409 actually has |
|---|---|
| `MapPawns.ColonyMutants` | `MapPawns.ColonyMutantsPlayerControlled` |
| `MapPawns.SpawnedColonyMutants` | `MapPawns.SpawnedColonyMutantsPlayerControlled` |
| `PawnsFinder.AllMaps_ColonyMutantsSpawned` | `PawnsFinder.AllMaps_ColonyMutantsSpawnedPlayerControlled` |
| `MutantDef.showOnColonistBar` | removed from the game |

**Writing those four against ref fails to compile.** Verify with:

```bash
./tools/rwapi.sh game-only find ColonyMutants
```

Scope note: the `PlayerControlled` suffix was introduced in **1.5.4409**. If the target game is an earlier 1.5 patch, these unsuffixed names may still be correct. The transferable lesson is not the specific rename — it is that **the compile reference can disagree with the runtime, so verify anything surprising against the game assembly.**

## Corrections to previously documented errors

A batch of 1.5/1.6 differences recorded from memory was checked against the real assemblies and **two fundamentals were wrong**:

- `Tile.biome` vs `Tile.PrimaryBiome` — **the `Verse.Tile` type does not exist in either 1.5 or 1.6.** What 1.6 has is `PlanetTile`. `WorldTile` is the type that actually exists.
- `Quest.ticksUntilAcceptanceExpiry` — present in both 1.5 and 1.6; 1.6 **renamed it to `acceptanceExpireTick`** (not "present in both versions unchanged").

Five more type names were simply wrong. Do not use them:

| What you might write | Real path in 1.5 |
|---|---|
| `Verse.GameComponentUpdate` | `Verse.GameComponent.GameComponentUpdate()` is a **method**, not a type |
| `Verse.PathFinder` | `Verse.AI.PathFinder` (only 1.6 moves it to `Verse.PathFinder`) |
| `RimWorld.RecipeDef` | `Verse.RecipeDef` |
| `RimWorld.WorldObject` | `RimWorld.Planet.WorldObject` |
| `Verse.Tile` | does not exist (the closest is `Verse.TileDef`) |

This is the general lesson: **a remembered API name is a hypothesis, not a fact.** `rwapi` decides.

## The other approach: multi-version directories

Both patterns are common in the mod ecosystem:

- **`#if` guards** — single file, but requires strict partitioning
- **Multi-version directories** — `1.5/Source/` + `1.6/Source/` side by side; free to edit, but the code is duplicated

`#if` is the better default for new mods: it keeps one copy of the logic and makes the version differences explicit and greppable. Multi-version directories are more practical when the *Def XML* also differs substantially between versions, since XML cannot be `#if`-guarded.
