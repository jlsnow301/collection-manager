# Real-Mod API Usage Patterns

> Source: a targeted survey of installed mods that ship `.cs` source, taken on one machine (65 mods containing 5,883 `.cs` files). Everything quoted here is **compiling, running 1.5 mod code** — "live" API usage that beats any documentation.
>
> The three best entry points to read in full:
> - `Mods/Pick Up And Haul/Source/` — the complete 1.5 reference for JobDriver / Toil / reachability / hauling
> - `Mods/RIMAPI/Source/RIMAPI/RimworldRestApi/Helpers/` — 20+ version guards, plus Pawn/map/combat-state read expressions
> - `Mods/Out of Combat Move Speed Boost (Continued)/Source/` — threat evaluation, end to end

**All paths below are relative to your `Mods/` directory.** The specific mod names depend on what you have installed — treat them as examples of the shape of a solution, and use `./tools/rwapi.sh` when the mod you need is not present.

> **Why this file contains path pointers and no code**
>
> This library is open source, so it **does not excerpt any third-party mod source** (some mods are GPL-3.0, and excerpting them would contaminate this repository's license). What is kept here is *conclusive knowledge* — what an API is called, how its parameters are passed, what the traps are — with `Mods/<mod>/<path>:<line>` pointing at a real location on the machine where the survey was taken. API signatures themselves are generated mechanically into `api/`, so there is never a reason to copy them out of someone else's code. When you need a composition example, open the file at the given line and read those dozen lines.
>
> Every `> read Mods/...` block below is a **pointer, not an excerpt**. If the file is not on your machine, look up the real signature with `rwapi` instead.

---

## 1. Reading Pawn state and needs

### 1.1 Need read/write: in 1.5, `CurLevel` is a normalized 0..1 float

> read `Mods/3434403034/Source/ResistanceRestraintsMod/HediffCompProperties_FoodDrain.cs:22`
> (a `HediffComp` subclass overriding `CompPostTick(ref float severityAdjustment)`; read ~10 lines from line 22)

**Conclusions**:
- `Need.CurLevel` is a **normalized 0..1 float** in 1.5 — so the upper-bound check is `> 1f`, **not `> MaxLevel`**
- The three-part null chain `Pawn?.needs?.food` is **mandatory**: both `needs` as a whole and the specific need (`food`) can be null
- The drain rate `Props.foodNeedIncreaseRate` is expressed **per game day**, so a per-tick callback must divide by `/60f`
- **Clamp low after draining** (`if (CurLevel < 0f) CurLevel = 0f;`) — `CurLevel` can be written negative
- When overriding `CompPostTick`, call `base.CompPostTick(ref severityAdjustment)` first

The rest variant of the same shape is at `Mods/3434403034/Source/ResistanceRestraintsMod/HediffCompProperties_RestBoost.cs:20`; its `// Apply per tick` comment reveals the unit conversion described above.

> ⚠️ Across the 409 surveyed mods there was **not a single call to `Need.Offset()` or `Need.MaxLevel`**. Operate on `CurLevel` directly.

### 1.2 Reading the full Pawn state in one place (the densest knowledge in this library, directly usable by a bot)

> read `Mods/RIMAPI/Source/RIMAPI/RimworldRestApi/Helpers/MapHelper.cs:220`
> (from `animals = map.mapPawns.AllPawns...`, read ~15 lines. This is the densest passage in the library; a bot's Pawn snapshot DTO can be designed straight from this field list)

**What it does**: iterates `map.mapPawns.AllPawns`, filters with LINQ down to Pawns whose `RaceProps?.Animal == true`, and `Select`s them into a DTO. The field selection is itself a checklist of *which Pawn properties are worth reading*.

**Key points**:
- `p.health` **is** the `Pawn_HealthTracker` property name (do not write `healthTracker`)
- `p.health.summaryHealth.SummaryHealthPercent` — summarized health percentage
- `needs.food.CurLevelPercentage` is a **read-only ratio, better suited to decisions than manipulating `CurLevel` directly** (you avoid handling 0..1 and MaxLevel yourself)
- `p.health.hediffSet.BleedRateTotal` — total bleed rate
- `p.health.hediffSet.hediffs` is a `List<Hediff>`; pair it with LINQ `.Any(h => h.TendableNow())` to answer "can this be bandaged right now"
- `hediffSet.HasHediff(HediffDefOf.Pregnant)` — the standard way to test for a Hediff
- `p.CurJobDef?.defName` — defName of the current Job
- `p.Downed` / `p.Dead` — status flags, read directly
- `p.gender.ToString()` — the `Gender` enum
- **Every one of these is null-guarded**: `p.health?.`, `p.needs?.`, `p.RaceProps?.` — not one can be omitted; `?? 1f` / `?? 0f` / `?? false` supply defaults. All of these fields can be null while a Pawn is offline or loading.
- Platform idiom: `?.` and `??` combine for "chained access with a fallback", one field per line.

### 1.3 Reading skills: `GetNamed`'s second parameter `false` means "do not throw"

> read `Mods/ToughnessSkillMod-master/Source/ToughnessSkillMod/Patch_ReduceBleedByToughness.cs:17`
> (a single-line call; 1 line is enough)

**Conclusions**:
- Read a skill with `pawn.skills.GetSkill(SkillDef)` — `skills` is a `Pawn_SkillTracker`, and `GetSkill` takes a `SkillDef`
- Obtain a `SkillDef` with `DefDatabase<SkillDef>.GetNamed(defName, false)`
- **The second parameter `false` on `GetNamed` means "do not throw"**; it returns `null` when the Def does not exist. Reading an optional custom skill requires this form (omitting the second parameter throws `ArgumentException`)
- The returned `Skill` can be null (the skill was never granted) — null-check before use; `Skill.Level` reads the level

---

## 2. Issuing Jobs / assigning tasks

### 2.1 JobDriver skeleton (fully working on 1.5)

> read `Mods/Pick Up And Haul/Source/PickUpAndHaul/JobDriver_HaulToInventory.cs:4`
> (the whole `JobDriver_HaulToInventory` class, ~20 lines from line 4. This is the canonical 1.5 JobDriver skeleton)

**Conclusions**:
- A JobDriver derives from `JobDriver` and **must override two methods**:
  - `TryMakePreToilReservations(bool errorOnFailed)` → `bool`, where you perform **reservations**
  - `MakeNewToils()` → `IEnumerable<Toil>`, where you `yield return` a sequence of Toils
- **`TryMakePreToilReservations` must reserve the target** — an AI bot issuing jobs without reserving causes two Pawns to race for the same target
- Reservation calls: `pawn.Reserve(Thing, Job)` for one, `pawn.ReserveAsManyAsPossible(IEnumerable<Thing>, Job)` for a batch
- `pawn` and `job` are base-class fields — **do not declare them yourself** (`job.targetQueueA` / `job.targetQueueB` / `job.targetB` also come from the base)
- `Toils_General.Wait(int ticks)` builds a wait Toil; `Toils_JobTransforms.ExtractNextTargetFromQueue(TargetIndex)` pulls the next target off the reservation queue
- `TargetIndex.A` / `.B` are the target-slot enums (Thing / Cell / Void are the three things a slot can carry)

### 2.2 The standard pair for moving a Pawn

> read `Mods/Pick Up And Haul/Source/PickUpAndHaul/JobDriver_HaulToInventory.cs:26`
> (the standard move-a-Pawn pair, ~6 lines from line 26)

**Conclusions**:
- Moving a Pawn = construct a `Toil` and give two delegates in an object initializer:
  - `initAction` — runs at the start, normally calls `pawn.pather.StartPath(target, pathEndMode)`
  - `defaultCompleteMode` — the **completion condition**; `ToilCompleteMode.PatherArrival` completes the Toil automatically on pathing arrival
- `FailOnDespawnedNullOrForbidden(TargetIndex)` — the **FailOn chain guard**: the Toil fails if the target is destroyed, becomes null, or turns forbidden. Mandatory with a bare `new Toil()`
- Useful `PathEndMode` values: `ClosestTouch` (close enough to interact — the hauling default) / `Touch` / `InteractionCell` (walk to the interaction cell, e.g. a workbench) / `OnCell` (must stand on that cell)

The chained form (with failure conditions) is at `Mods/2411722784/1.5/Source/RimDeed2/Misc/JobDriver_UseRimDeed.cs:23`:
- `Toils_Goto.GotoCell(TargetIndex.A, PathEndMode.InteractionCell)` returns an already-configured Toil — no `initAction` needed
- `.FailOn((Toil to) => condition)` — fails when the condition is `true`. Inside the condition, get the Pawn via `to.actor` and the target Thing via `actor.jobs.curJob.GetTarget(TargetIndex.A).Thing`, cast it, then call its method
- **`FailOn` can be chained multiple times**, evaluated in chain order

### 2.3 Three ways to force a job

> read `Mods/3434403034/Source/ResistanceRestraintsMod/CompProperties_TogglePrisonerGizmo.cs:160`
> (three branches for forcing a job, ~20 lines; see also the "queue rather than preempt" variant at `:135` in the same file)

**Conclusions** — three entry points, in increasing order of force:
- **① Queue without interrupting**: `warden.jobs.jobQueue.EnqueueFirst(job)` — put it at the head of the queue; it runs after the current Job finishes. Returns bool.
- **② Take immediately**: `warden.jobs.TryTakeOrderedJob(job)` — takes it whenever the Pawn has nothing to do, ignoring the current Job.
- **③ Force-preempt**: `prisoner.jobs.StartJob(job, JobCondition.InterruptForced, null, true)` — preempts the current Job outright.
- Global queueing (when a Pawn cannot be given anything): `prisoner.Map.pawnDestinationReservationManager.Reserve(null, job, prisoner.Position)`
- **`JobCondition` is the key 1.5 enum**: `InterruptForced` = forced interruption is allowed
- `StartJob`'s 4th parameter `true` = may still be interrupted by the player's forced jobs afterwards
- The property is named `jobs` (`Pawn_JobTracker`), not `jobTracker`

> ⚠️ Recommended order when a bot issues jobs: **② > ① > ③**. ③ interrupts what the player is doing (drafting, tending wounds) — do not use it unless necessary.

### 2.4 Two ways to write a JobDefOf

Form A — `[DefOf]` + static constructor (the 1.5 mainstream)
> read `Mods/3434403034/Source/ResistanceRestraintsMod/WorkGiver_Warden_RemoveImmobility.cs:55`
> (a `[DefOf]` static class, lines 55-63)

**Conclusions**:
- A `static class` marked `[DefOf]`, where each field corresponds to a Def's `defName` and the field type is the Def type
- **The static constructor must call `DefOfHelper.EnsureInitializedInCtor(typeof(YourClass))`**, or every field stays null
- Usage: `JobDefOf_SilkCircuit.SilkCircuit_RemoveImmobility`
- Pair it with `JobMaker.MakeJob(JobDef, target)` to construct the Job (an instance is at `:47` in the same file)

Form B — `DefDatabase<JobDef>.GetNamed` (lazy)
> read `Mods/rjw-master/1.6/Source/Common/xxx.cs:165`
> (a single-line field declaration; 1 line is enough)

**Conclusions**:
- The form: `public static readonly JobDef xxx = DefDatabase<JobDef>.GetNamed("JoinInBed");`
- ⚠️ **Form B yields `null` if accessed before Defs are loaded.** `static readonly` only guarantees one assignment, not that the Def exists at assignment time — which is exactly why Form A uses a constructor to guarantee initialization.
- When mixing both forms, **prefer Form A** (it has the `EnsureInitializedInCtor` guarantee)

### 2.5 ThinkNode (an AI decision node)

> read `Mods/JecsTools Unofficial 1.6/Source/AllModdingComponents/ThinkNodes/JobGiver_GoToClosestThingDef.cs:13`
> (the full `TryGiveJob`, ~18 lines from line 13; the target-search logic is at `:50` in the same file)

**Conclusions**:
- **A `ThinkNode_JobGiver` subclass only needs to override `TryGiveJob(Pawn pawn)`**, returning a `Job` or `null` (`null` = this node passes, handing off to the next ThinkNode)
- Once you have a candidate `Thing`, the **standard three gates** (ordered cheapest-first, so reject on the cheap checks before paying for the expensive ones):
  1. `thing.Position.IsValid` — invalid position, give up immediately
  2. `pawn.CanReach(thing.Position, PathEndMode.ClosestTouch, maxDanger)` — reachability **and** danger in one check
  3. Distance threshold `IntVec3Utility.DistanceTo(thing.Position, pawn.Position) < 10f` — too close to be worth the trip
- Building the Job: `JobMaker.MakeJob(JobDefOf.Goto, thing.Position)` — note `Goto`'s target parameter is an **IntVec3 position**, not a Thing
- `job.locomotionUrgency = LocomotionUrgency.Sprint` — **an enum in 1.5** (not 1.6's 0..1 float)
- Standard entry point for the nearest target: `GenClosest.ClosestThingReachable(pawn.Position, pawn.Map, thingRequest, PathEndMode.Touch, traverseParms, 200f)` — parameters in order: **start, map, `ThingRequest` (the filter), pathing mode, `TraverseParms`, max radius `200f`. Change the filter by changing the `ThingRequest`; do not hand-roll your own iteration.

---

## 3. Combat AI / threat evaluation

### 3.1 The threat enumeration: `map.attackTargetsCache`

> read `Mods/Out of Combat Move Speed Boost (Continued)/Source/OOCMoveSpeedBoost/CustomGenHostility.cs:21`
> (full `AnyHostileActiveThreatTo`, ~22 lines from line 21. The method signature itself is the most valuable takeaway)

**Conclusions** — the signature:
`AnyHostileActiveThreatTo(Map map, Faction faction, out IAttackTarget threat, bool countDormantPawnsAsHostile = false, bool countSolitaryInsectsAsHostile = true)`

- **The core entry point for "should we fight"**: `map.attackTargetsCache.TargetsHostileToFaction(faction)` — **gets every hostile target in one call**, no need to scan `mapPawns` yourself
- `attackTargetsCache` hangs off `map`; the property name is lower camel case
- **`IAttackTarget` is 1.5's unified target interface**, implemented by both Pawns and turrets — so combat AI code should be written against `IAttackTarget`, not `Pawn`
- `IAttackTargetSearcher` is the **attacker-side** interface (who is attacking it); `target.ThreatDisabled(searcher)` uses it to test whether the target has been disabled by threat rules
- `target.Thing` gets the underlying `Thing` back from an `IAttackTarget`
- The `out` parameter is assigned `null` at the end of the method — C# requires every path to assign, so do not forget the failure paths
- The two optional bools are **policy switches, not API requirements**: `countDormantPawnsAsHostile` decides whether dormant Pawns count as a threat, `countSolitaryInsectsAsHostile` decides whether lone insects (`p.RaceProps.Insect && p.GetLord() == null`) count

### 3.2 Item-by-item threat evaluation (the complete "can we fight it" criteria)

> read `Mods/Out of Combat Move Speed Boost (Continued)/Source/OOCMoveSpeedBoost/CustomGenHostility.cs:46`
> (full `IsActiveThreatTo`, ~25 lines from line 46. This is the complete "can we fight it" criteria — copy the order)

**Conclusions** — the signature: `IsActiveThreatTo(IAttackTarget target, Faction faction)`

**The criteria chain** (any one unsatisfied means "not a threat"):
1. `target.Thing.HostileTo(faction)` — must be hostile
2. `target.Thing is not IAttackTargetSearcher` — the target must be able to fight back
3. `target.ThreatDisabled((IAttackTargetSearcher)null)` — not disabled by threat rules
4. Lord is not `LordJob_DefendAndExpandHive`, **or** the current Duty is not `DutyDefOf.AssaultColony` — exclude defensive clusters and clusters currently executing a raid
5. `targetPawn.IsPrisoner` is `true` — prisoners are not a threat
6. `TryGetComp<CompCanBeDormant>() is { Awake: false }` — dormant does not count
7. `TryGetComp<CompInitiatable>() is { Initiated: false }` — not yet initiated (just spawned) does not count
8. **Reachability**: if `!target.Thing.Spawned`, treat as reachable; if spawned, `target.Thing.Map.reachability.CanReachUnfogged(target.Thing.Position, traverseParms)`

**Key API details**:
- `lord is { LordJob: LordJob_DefendAndExpandHive }` is the **1.5 property-pattern syntax** (a nested property pattern testing the Lord's current LordJob type)
- `targetPawn.mindState.duty.def != DutyDefOf.AssaultColony` — `mindState.duty` reads the current Duty, and `DutyDefOf` is the vanilla Def reference
- `TraverseParms.For(targetPawn)` uses the Pawn's own traversal abilities; for non-Pawn targets fall back to `TraverseParms.For(TraverseMode.PassDoors)`
- The `TryGetComp<T>()` generic form needs no prior `GetComp` call and works directly inside a property pattern

### 3.3 Creating a Lord cluster

> read `Mods/1938420742/1.5/Source/VEE/IncidentWorker/HuntingParty.cs:50` (custom LordJob, single-line call)
> read `Mods/1938420742/1.5/Source/VEE/Hediffs/HediffComp_Traitor.cs:32` (reusing a vanilla LordJob, multi-line call)

**Conclusions**:
- Signature: `LordMaker.MakeNewLord(Faction lordFaction, LordJob lordJob, Map map, IEnumerable<Pawn> pawns)` — puts a whole group of Pawns into one Lord in a single call
- A custom LordJob's constructor **takes the Faction as its first parameter** (`new LordJob_HuntingParty(faction, targets)`)
- When reusing a vanilla LordJob, `LordJob_AssaultColony(faction, ...)` is followed by a run of bools. **⚠️ In 1.5 it takes 8 arguments** (1.6 changed the signature) — if a bot builds its own Lord, confirm the actual parameter count with `rwapi` rather than copying a 1.6 tutorial
- Accessing the current Lord: `pawn.GetLord()` (can be null, so use `?.`); the Lord's current task is `lord.LordJob`

### 3.4 Reading weapons/Verbs: 1.5 uses `equipment.Primary`

> read `Mods/RIMAPI/Source/RIMAPI/RimworldRestApi/Services/Pawns/CombatService/CombatService.cs:174` (conditional fragment)
> read `Mods/RIMAPI/Source/RIMAPI/RimworldRestApi/Helpers/CombatTacticsHelper.cs:582` (assignment form)

**Conclusions**:
- **In 1.5 it is `pawn.equipment.Primary`** (**not** 1.6's `equipmentTracker.GetPrimaryEquipment()`)
- The `pawn.equipment` property is named `equipment` (not `equipmentTracker`), and `Primary` is of type `ThingWithComps`
- Because it returns a `ThingWithComps` rather than a `Weapon`, **you must `.TryGetComp<CompEquippable>()` and then take `.PrimaryVerb`** — not one of those two `?.` can be omitted
- `verb.CanHitTargetFrom(from, target)` — the **core "can we hit it" decision**, returns bool; `from` and `target` are both `Vector3`/`IntVec3` positions
- The full chain: `pawn.equipment.Primary.TryGetComp<CompEquippable>()?.PrimaryVerb?.CanHitTargetFrom(pawn.Position, other) == true` — a null at any of the three links means "cannot hit"
- To iterate all equipment: `equipmentTracker.AllEquipmentListForReading`, see `Mods/JecsTools Unofficial 1.6/Source/AllModdingComponents/CompDeflector/StatWorker_DeflectionChance.cs:27`
- `TryGetComp<T>()` vs `GetComp<T>()`: the former returns null instead of throwing, so prefer it inside conditional logic

---

## 4. Maps / items / buildings

### 4.1 Prefer `listerThings` for resource lookup (an engine-maintained index, an order of magnitude faster than scanning cells)

> read `Mods/RT Solar Flare Shield/Source/CompRTSolarFlareShield.cs:101` (iterating by group)
> read `Mods/3033901359/Source/AdaptiveStorage/GraphicsDef.cs:164` (iterating by Def)

**Conclusions**:
- `map.listerThings` is an index the engine **maintains in advance**; iterating it is an order of magnitude faster than walking `thingGrid` cell by cell — so it is the first choice for resource lookup
- By category: `listerThings.ThingsInGroup(ThingRequestGroup.X)`. Common groups: `BuildingArtificial` / `Pawn` / `Corpse` / `Item`
- By specific Def: `listerThings.ThingsOfDef(thingDef)` — more precise when you want one particular thing
- Everything: `listerThings.AllThings`
- The `foreach` variable type is inferred from the contents in both cases (`ThingsOfDef` yields `Thing`)

### 4.2 Low-level grid access (performance-sensitive paths)

> read `Mods/3033901359/Source/AdaptiveStorage/Utility/StoreUtilityExtensions.cs:13`
> (the `GetThingListUnchecked` extension method; lines 13-17 hold the `IntVec3` and `IntVec2` overloads)

**Conclusions**:
- `map.thingGrid` is a **field** in 1.5 (not a method — see section 7)
- Low-level access takes two steps: `map.cellIndices.CellToIndex(cell.x, cell.z)` converts a cell to an index, then `map.thingGrid.ThingsListAtFast(index)` returns everything on that cell
- `ThingsListAtFast` **does no bounds checking** — the caller guarantees `CellToIndex` is legal. Use it only on performance-sensitive paths; `ThingsListAt` is the checked, slower version
- `CellToIndex` exists in both 1.5 and 1.6
- Single item by category: `thingGrid.ThingAt(cell, ThingCategory.Pawn)`
- Storage-zone ownership: `cell.GetSlotGroup(map)`
- Worth copying: the file wraps those two low-level calls in an extension method, so business code only ever writes `cell.GetThingListUnchecked(map)`

### 4.3 Radial search

> read `Mods/2688941031/1.3/Source/VOE/Outpost_Artillery.cs:143` (two lines of `GenRadial`)

**Conclusions**:
- Cells within radius r: `GenRadial.NumCellsInRadius(r)`
- Offset of the i-th cell: `GenRadial.RadialPattern[i]` (an `IntVec3` vector, added directly to the center cell)
- Standard usage: `for (int i = 0; i < GenRadial.NumCellsInRadius(r); i++) { var c = center + GenRadial.RadialPattern[i]; }` — **do not compute cell offsets yourself**
- Finding open ground / a position: `CellFinder.RandomSpawnCellForPawnNear(center, map)`, `CellFinder.RandomEdgeCell(...)`

### 4.4 Three variants of the reachability check

> read `Mods/Pick Up And Haul/Source/PickUpAndHaul/WorkGiver_HaulToInventory.cs:268` (Thing target)
> same file `:571` (Cell target)
> read `Mods/Out of Combat Move Speed Boost (Continued)/Source/OOCMoveSpeedBoost/CustomGenHostility.cs:72` (fog-ignoring version)

**Conclusions** — two overloads, differing only in whether the target is a **Thing** or an **IntVec3**:
- Thing version: `map.reachability.CanReach(center, closestThing, pathEndMode, traverseParms)`
- Cell version: `carrier.Map.reachability.CanReach(intVec, thing, PathEndMode.ClosestTouch, TraverseParms.For(carrier))`
- **`TraverseParms.For(carrier)` uses the caller's own traversal abilities** (can open doors, climb ladders, jump deep pits) — more accurate than constructing a `TraverseParms` yourself
- **`CanReachUnfogged(pos, traverseParms)` ignores the fog of war** — unexplored areas count as reachable. **This is normally what an AI bot should use to answer "can I get there"** (a bot's reachability differs from the player's view; that mismatch is a common source of confusion)
- `reachability` hangs off `map`; the property name is lower camel case
- Shorthand: `pawn.CanReach(target, PathEndMode.Touch, Danger.Some)` — see `Mods/JecsTools Unofficial 1.6/Source/AllModdingComponents/JecsTools/Utility/FirelessTrashUtility.cs:74`; the `Danger` enum caps tolerated danger (`None` / `Some` / `Maximum`)

---

## 5. Harmony patch patterns

### 5.1 Form A: `typeof + nameof` (rename-safe, recommended)

> read `Mods/3033901359/Source/AdaptiveStorage/HarmonyPatches/AdjustThingTemperature.cs:10`
> read `Mods/3033901359/Source/AdaptiveStorage/HarmonyPatches/StorageLimit.cs:15`

**Conclusions** — the two parameter combinations Form A takes:
- **Patching a property (getter)**: `[HarmonyPatch(typeof(Thing), nameof(Thing.AmbientTemperature), MethodType.Getter)]` — three parameters
- **An ordinary method**: `[HarmonyPatch(typeof(GridsUtility), nameof(GridsUtility.GetMaxItemsAllowedInCell))]` — two parameters
- ⚠️ **A patched property getter must specify `MethodType.Getter` explicitly** — in 1.5 `AmbientTemperature` is a property (a `Thing` property getter), and Harmony needs that third parameter to know it is a getter; omit it and the patch fails or never fires. Plain methods do not need it
- `nameof(...)` is **rename-safe**, which is why it beats a string literal

### 5.2 Form B: `TargetMethod()` + `AccessTools` (when you must handle overloads)

> read `Mods/3481793834/1.5/Sauce/Class1.cs:59` (`[HarmonyPatch]` + `TargetMethod()`)
> same file `:104` (`AccessTools.Method` locating the patch's own helper method)

**Conclusions**:
- Form B is for when the **target method is overloaded, or its name changes across versions**: put the target resolution in `TargetMethod()` instead of in the attribute
- `[HarmonyPatch(typeof(TickManager), "TickManagerUpdate")]` — the target is named with a **string** (here precisely because the name was renamed across versions)
- `AccessTools.Method(typeof(PatchClass), nameof(HelperMethod))` — locates a helper method **inside your own patch class**, for use as a `transpiler` argument: replacing an IL constant with a method call (the `Ldc_R4` replacement near `:104` in that file is exactly this use)
- Pair it with `AccessTools.GetMethod()` inside `TargetMethod()` to **select an overload dynamically by parameter type**

> Note that this mod uses a dual 1.5/1.6 directory layout — check whether you are reading `v1.5/` or the root directory.

### 5.3 Version-conditional Harmony targets (a real API migration)

The same patch across three version directories; reading the `AccessTools` calls inside `TargetMethod()` shows the migration directly:

> read `Mods/RT Solar Flare Shield/Source/Patch_PowerNetTick.cs:9` (root = current 1.5, lines 9-19)
> read `Mods/RT Solar Flare Shield/v1.5/Source/Patch_PowerNetTick.cs:17` (the 1.5 version, lines 17-18)
> read `Mods/RT Solar Flare Shield/v1.1/Source/Patch_PowerNetTick.cs:17` (an older version, lines 17-18)

**Version differences** (this is the core value of this section):

| | v1.1 (the 1.1 era) | 1.5 |
|---|---|---|
| `GameConditionManager` side | `AccessTools.PropertyGetter(...)` | `AccessTools.Method(...)` |
| Target name | `nameof(...ElectricityDisabled)` | same name |
| Prefix method name | `ConditionIsActive` | `ElectricityDisabled` |

- **A member changed from a property into a method** — `ElectricityDisabled` was originally a **property**, hence `AccessTools.PropertyGetter(...)`; from 1.5 onward it is a **method**, so it must be `AccessTools.Method(...)`. **When migrating an API, establish "property or method?" first — choosing wrong makes the patch fail silently.**
- **The prefix method was renamed too**: `ConditionIsActive` → `ElectricityDisabled`, and the second argument of `AccessTools.Method(typeof(PatchClass), nameof(...))` has to change with it
- ⚠️ In this situation **`#if` version guards must cover three places at once**: the `[HarmonyPatch]` attribute itself, `TargetMethod()`'s return, and the `AccessTools` call. Guarding only one produces "it compiles but the patch does nothing"
- Three directories coexisting (root / `v1.5/` / `v1.1/`) is a common multi-version mod layout — confirm which version you want before reading a file

---

## 6. Defs / XML definitions

### 6.1 Required About.xml fields

> read `Mods/Out of Combat Move Speed Boost (Continued)/About/About.xml:1`
> (the complete file, ~30 lines — the canonical 1.5 About.xml skeleton)
> a multi-version dependency example is at `Mods/Pick Up And Haul/About/About.xml:15` (`<modDependenciesByVersion>` through `:64`)

**Conclusions**:
- Root element `<ModMetaData>`, declared with `<?xml version="1.0" encoding="utf-8"?>`
- **Required**: `name`, `author`, `packageId`, `description`
- **`packageId` format = `author.modname`, all lowercase, no spaces** — the Workshop's unique identifier, e.g. `someone.mymodname`
- **`supportedVersions` must list `1.5`** for a 1.5 game to load it (written as `<li>1.5</li>`)
- `author` may list several names, comma-separated
- Each entry in `modDependencies` is an `<li>` containing `packageId` / `displayName` / `steamWorkshopUrl` / `downloadUrl` (use the latter for GitHub releases)
- **`loadAfter` should list `brrainz.harmony`** — it only controls load order rather than being a hard dependency, which is why it is the recommended mechanism
- **Do not ship `0Harmony.dll`** — see the version-confusion note in `README.md`
- **Multi-version differentiated dependencies**: wrap them in `<modDependenciesByVersion>`, with one `<v1.1>` / `<v1.6>` tag per version, each containing its own `<li>` dependency block (see `Mods/Pick Up And Haul/About/About.xml:15-64`)

### 6.2 A complete ThingDef (a 1.5 building)

> read `Mods/RT Solar Flare Shield/Defs/ThingDefs/Building_RTMagneticShield.xml:4`
> (the complete building Def, lines 4-76)

**Key fields**:
- `defName` — **required**, `author.className` style, globally unique
- `label` — in-game display name (goes through translation)
- `thingClass` — **this determines the C# class**. Buildings `Building`, items `Thing`, machines `Building` + comps
- `category` — `Building` / `Item` / `Filth`
- `thingCategories` — a `<li>` list deciding the build-tab category (e.g. `BuildingsPower`)
- `designationCategory` — the sub-category tab (e.g. `Power`)
- `size` — `(width, height)` in cells; `(2,2)` means it occupies 4 cells
- `minifiedDef` — the Def it becomes when deconstructed (a `MinifiedThing`)
- `statBases` — `<MaxHitPoints>` / `<WorkToBuild>` / `<Mass>` / `<Beauty>` / `<Flammability>`
- `costList` — **keys are ThingDef names, values are counts**, e.g. `<Steel>100</Steel>`, `<ComponentIndustrial>10</ComponentIndustrial>`
- `researchPrerequisites` — a `<li>` list of `ResearchProject` defNames
- `comps` — each `<li>`'s **`Class` attribute points at your `CompProperties` subclass**, and the inner `<compClass>` points at the implementing class. Example: `<li Class="CompProperties_Power">` + `<compClass>CompPowerTrader</compClass>` + `<basePowerConsumption>50</basePowerConsumption>`
- `comps` can stack several parameterless components, e.g. `<li Class="CompProperties_Breakdownable"/>`
- ⚠️ **`passability` / `fillPercent` / `pathCost` affect pathing cost** — a bot placing buildings must account for this: `PassThroughOnly` allows passage but is slower, and `pathCost>1` significantly slows pathing for nearby Pawns, so do not drop buildings on main routes
- Buildings should include `CompProperties_Breakdownable`, or they cannot be deconstructed

### 6.3 A FactionDef (1.5)

> read `Mods/1201382956/v1.5/Defs/FactionDefs/Factions_Arcane.xml:4`
> (the complete faction Def, lines 4-122)

**Fields that matter for combat AI**:
- `canSiege` — **can it participate in sieges** (i.e. will it come attack you)
- `canStageAttacks` — can it stage raids
- `canMakeRandomly` — whether it is generated randomly
- `techLevel` — tech level (`Neolithic` etc.), affects equipment strength
- `autoFlee` — whether it flees automatically when routed (`false` = fights to the death)
- `earliestRaidDays` — earliest raid day
- `settlementGenerationWeight` — map-generation weight
- `requiredCountAtGameStart` — how many are needed at game start

**Other fields**:
- `defName` / `label` / `pawnSingular` / `pawnsPlural` (singular/plural Pawn names) / `leaderTitle`
- `colorSpectrum` — a `<li>` list, each entry `(r, g, b)` in 0..1
- `factionNameMaker` / `settlementNameMaker` — use the vanilla Namers, e.g. `NamerFactionOutlander`, `NamerSettlementOutlander`
- **Raid point curves** (a bot uses these to estimate threat scale): `maxPawnCostPerTotalPointsCurve` from `:58`, `raidLootValueFromPointsCurve` from `:59` — internally `<points>` plus `<li>(points, value)</li>`
- **Raid composition**: `pawnGroupMakers` (from `:69`), each `<li>` using `<kindDef>` for its purpose (`Combat` etc.), weighting by Pawn name inside, e.g. `<SeerBowman>10</SeerBowman>`
- More: `backstoryCategories`, `hairTags`, `caravanTraderKinds` / `baseTraderKinds`

---

## 7. Not-found list (do not invent these from general knowledge)

The following could **not be found** in the 5,883 `.cs` files across the 409 surveyed mods. **Not being found does not mean the API does not exist — only that no surveyed mod used it.** When you need one of these, query the real signature with `rwapi`.

| Target | Status | What was searched |
|---|---|---|
| `Need.Offset()` | not found | 1.5 mods write `CurLevel` directly. **Operate on `CurLevel` directly** |
| `Need.MaxLevel` | not found | everything measured in 1.5 uses the literal `1f` (`CurLevel` is already normalized to 0..1) |
| `Pawn_TileTracker` | not found | 1.5 uses `pawn.Position` / `map.PositionToCell` |
| `Pawn_WorkTracker.GetPriority` | not found | work is handled by the vanilla WorkGiver; mods do not read priorities |
| `Pawn_CombatTracker` | not found | mods use `map.attackTargetsCache` to bypass it |
| `ThreatAssessment` / `Pawn_ThreatEvaluator` | not found | use `IAttackTarget.ThreatDisabled(searcher)` instead |
| `AttackTargetFinder.BestAttackTarget` | not found | only found as a patch target: `HarmonyPatch(typeof(AttackTargetFinder), "BestAttackTarget")` (read `Mods/Out of Combat Move Speed Boost (Continued)/Source/OOCMoveSpeedBoost/ATF_BAT.cs:8`) |
| `ResearchDef` XML | not found | one mod references `ResearchProject_RTMagneticShield` but its definition file was missing from that install. To build a ResearchDef, reference the vanilla Defs |
| `FindClosestCell` | not found | 1.5 uses `GenClosest.ClosestThingReachable` or `CellFinder.*` |
| `Map.GetThingGrid()` | not found | in 1.5 it is the **field** `map.thingGrid`, not a method |
| A complete `ThinkTree` XML | not found | mods only add `ThinkNode` subclasses; they do not write a full ThinkTree (that is vanilla behaviour) |
