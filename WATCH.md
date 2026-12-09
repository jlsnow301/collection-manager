# WATCH

The title-menu smoke harness needed to bypass `ModLister.RebuildModList`: booting it outside RimWorld reaches uninitialized preferences. Its patch inventory also needed the actual five-argument `DoModList` signature, including both `ref` parameters. Both issues were in the harness; the installed-API smoke check passed after correction.

The title-menu smoke harness reported a nonempty `WindowStack.Count` without supplying a window at index zero. `CanDrawNotice` now inspects each window. Supplying the dialog fixture fixed the harness; the installed-API smoke check passed.

The installed-API probe initially looked for a global `ilspycmd` shim that was not present. The cached `ilspycmd.cmd` in the prior temporary tool directory worked; `rwapi doctor` confirmed the installed assembly and extractor.

The performance regression tests initially failed to compile without `using System` for `Array`. The startup test also tried to consume announcements before the queued lookup wave drained; the title-screen announcement intentionally waits for all queued lookups.

Reusable verification guidance lives in the [local RimWorld modding skill](.omp/skills/rimworld-modding-local/SKILL.md#references).
