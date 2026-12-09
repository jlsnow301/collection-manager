# WATCH

The title-menu smoke harness needed to bypass `ModLister.RebuildModList`: booting it outside RimWorld reaches uninitialized preferences. Its patch inventory also needed the actual five-argument `DoModList` signature, including both `ref` parameters. Both issues were in the harness; the installed-API smoke check passed after correction.

The title-menu smoke harness reported a nonempty `WindowStack.Count` without supplying a window at index zero. `CanDrawNotice` now inspects each window. Supplying the dialog fixture fixed the harness; the installed-API smoke check passed.

The installed-API probe initially looked for a global `ilspycmd` shim that was not present. The cached `ilspycmd.cmd` in the prior temporary tool directory worked; `rwapi doctor` confirmed the installed assembly and extractor.

The performance regression tests initially failed to compile without `using System` for `Array`. The startup test also tried to consume announcements before the queued lookup wave drained; the title-screen announcement intentionally waits for all queued lookups.

The welcome-tour API probe returned exit code 1 after its final filtered Unity event lookup despite printing matches. Targeted follow-up probes confirmed the installed button and window APIs.

The welcome-tour smoke harness initially hit missing game fonts and preferences and omitted `CollectionProfile`'s optional constructor argument in reflection. It passed with those fixtures supplied and with `CollectionsIntegration` owning Harmony registration; manually registering the toolbar patch first applied its transpiler twice.

Reusable verification guidance lives in the [local RimWorld modding skill](.omp/skills/rimworld-modding-local/SKILL.md#references).
