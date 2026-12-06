1. Do not write code comments. Prefer descriptive variables instead.
2.  YAGNI: Build only what is needed to complete the task. Look for opportunities to cut code, share implementations, and clean.
3. If code cannot be made self explanatory, you can colocate DIARY.md.
4. If a tool call or procedure fails unexpectedly, write this down in a WATCH.md colocated to the files.

6. After the final code edit for a suggested feature, quit RimWorld normally if it is running; do not passively queue the install or force-kill the game. Once it exits, run `dotnet build Source/Collections.csproj -c Release`. If the build succeeds, install `Assemblies/Collections.dll` into the existing local `<RimWorld>/Mods/Collections/Assemblies/` directory and verify that the installed DLL's SHA-256 matches the Release artifact. Report the build and install results. Do not launch RimWorld unless the user asks.