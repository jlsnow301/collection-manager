using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;

namespace Collections;

[HarmonyPatch(typeof(Page_ModsConfig), "DoBottomButtons", typeof(Rect))]
internal static class AddonsBottomButtons
{
    private const float CollectionsWidth = 100;
    private static readonly Type MenuClosure = AccessTools.Inner(typeof(Page_ModsConfig), "<>c__DisplayClass73_0");
    private static readonly MethodInfo IncompatibleOption = AccessTools.DeclaredMethod(MenuClosure, "<DoBottomButtons>b__3", Type.EmptyTypes);
    private static readonly MethodInfo DisabledOption = AccessTools.DeclaredMethod(MenuClosure, "<DoBottomButtons>b__4", Type.EmptyTypes);

    private static void Prefix(ref Rect r) => r.width = 3 * (150 + 16 + 4) + CollectionsWidth + 16;

    private static void DrawCollections(WidgetRow row, Page_ModsConfig page)
    {
        var rect = row.ButtonRect("Collections", CollectionsWidth);
        if (Widgets.ButtonText(rect, "Collections"))
            Find.WindowStack.Add(new CollectionsPage(page));

        if (Event.current.type != EventType.Repaint)
            return;

        if (!CollectionsMod.WelcomeTourShown)
        {
            Find.WindowStack.Add(new CollectionWelcomeTour(page));
            CollectionsMod.MarkWelcomeTourShown();
        }

        if (Find.WindowStack.WindowOfType<CollectionWelcomeTour>() is { } tour && tour.ModsPage == page)
            CollectionWelcomeTour.Highlight(rect);
    }

    private static List<ModMetaData> CopyScope(List<ModMetaData> rendered) => new(rendered);

    private static void ConfirmUnsubscribe(Page_ModsConfig page, IEnumerable<ModMetaData> eligible)
    {
        var targets = new List<(ModMetaData Mod, ulong Id)>();
        var ids = new HashSet<ulong>();

        foreach (var mod in eligible)
        {
            if (!mod.OnSteamWorkshop)
                continue;

            var id = CollectionsIntegration.PublishedFileId(mod);
            if (id != 0 && ids.Add(id))
                targets.Add((mod, id));
        }

        if (targets.Count == 0)
        {
            Find.WindowStack.Add(new Dialog_MessageBox("No Workshop mods match this option."));

            return;
        }

        var names = targets.Select(target => CollectionProvenance.ItemLabel(target.Mod.Name, target.Id)).ToLineList();
        Find.WindowStack.Add(Dialog_MessageBox.CreateConfirmation(
            $"{"ConfirmUnsubscribeFromMultiple".Translate(names)}\n\nRequests run only on the title screen and pause while a save is loaded.", () =>
            {
                foreach (var target in targets)
                    CollectionsIntegration.QueueSubscription(target.Id, subscribe: false, started: () =>
                    {
                        if (Find.WindowStack.WindowOfType<Page_ModsConfig>() == page &&
                            CollectionsIntegration.Installed(target.Id) == target.Mod)
                            target.Mod.enabled = false;
                    });
            }, destructive: true));
    }

    [HarmonyPatch]
    private static class ScopedOptions
    {
        private static IEnumerable<MethodBase> TargetMethods() => [IncompatibleOption, DisabledOption];

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var native = AccessTools.DeclaredMethod(typeof(Page_ModsConfig), "UnsubscribeMods", [typeof(IEnumerable<ModMetaData>)]);
            var replacement = AccessTools.DeclaredMethod(typeof(AddonsBottomButtons), nameof(ConfirmUnsubscribe));
            var confirmations = 0;

            foreach (var instruction in instructions)
            {
                if (instruction.Calls(native))
                {
                    instruction.operand = replacement;
                    confirmations++;
                }

                yield return instruction;
            }

            if (confirmations != 1)
                throw new InvalidOperationException("The scoped Mods menu confirmation anchor could not be located.");
        }
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var constructor = AccessTools.Constructor(typeof(WidgetRow), [typeof(float), typeof(float), typeof(UIDirection), typeof(float), typeof(float)]);
        var endGroup = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.EndGroup), Type.EmptyTypes);
        var nativeLists = AccessTools.DeclaredMethod(typeof(Page_ModsConfig), "ModListsInOrder", Type.EmptyTypes);
        var renderedLists = AccessTools.DeclaredMethod(typeof(AddonsPage), nameof(AddonsPage.ListsForBottomButtons));
        var scope = AccessTools.DeclaredField(MenuClosure, "filteredInactiveMods");
        var copyScope = AccessTools.DeclaredMethod(typeof(AddonsBottomButtons), nameof(CopyScope));
        var row = generator.DeclareLocal(typeof(WidgetRow));
        var rows = 0;
        var groups = 0;
        var listReads = 0;
        var scopeCopies = 0;

        foreach (var instruction in instructions)
        {
            if (instruction.Calls(nativeLists))
            {
                instruction.operand = renderedLists;
                listReads++;
            }

            if (instruction.opcode == OpCodes.Ldftn && Equals(instruction.operand, IncompatibleOption))
            {
                yield return new CodeInstruction(OpCodes.Dup).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Ldfld, scope);
                yield return new CodeInstruction(OpCodes.Call, copyScope);
                yield return new CodeInstruction(OpCodes.Stfld, scope);
                scopeCopies++;
            }

            if (instruction.Calls(endGroup))
            {
                yield return new CodeInstruction(OpCodes.Ldloc, row).MoveLabelsFrom(instruction).MoveBlocksFrom(instruction);
                yield return new CodeInstruction(OpCodes.Ldarg_0);
                yield return new CodeInstruction(OpCodes.Call, AccessTools.DeclaredMethod(typeof(AddonsBottomButtons), nameof(DrawCollections)));
                groups++;
            }

            yield return instruction;
            if (instruction.opcode == OpCodes.Newobj && Equals(instruction.operand, constructor))
            {
                yield return new CodeInstruction(OpCodes.Dup);
                yield return new CodeInstruction(OpCodes.Stloc, row);
                rows++;
            }
        }

        if (rows != 1 || groups != 1 || listReads != 1 || scopeCopies != 1)
            throw new InvalidOperationException("The native Mods bottom button or rendered scope anchors could not be located.");
    }
}
