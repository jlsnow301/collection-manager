This is a Rimworld mod that allows users to follow collections on steam. It adds to the 'addons' screen.



1. Do not write code comments. Prefer descriptive variables instead. `scripts/install.ps1` is exempt.
2. YAGNI: Build only what is needed to complete the task. Look for opportunities to cut code, share implementations, and clean.
3. If code cannot be made self explanatory, you can colocate DIARY.md.
4. If a tool call or procedure fails unexpectedly, write this down in a WATCH.md colocated to the files.
5. Aim for one class per file, around 300 lines tops. Separate concerns to make things readable and testable.
6. After the final code edit for a suggested feature, build and install with `scripts/install.ps1`.
7. All changes must be viewed within the lens of backwards compatibility. If the change would be breaking and interrupt user experience, you must announce this. 