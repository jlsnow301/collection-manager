using System;
using System.Collections.Generic;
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

    private static void Prefix(ref Rect r) => r.width = 3 * (150 + 16 + 4) + CollectionsWidth + 16;

    private static void DrawCollections(WidgetRow row, Page_ModsConfig page)
    {
        if (row.ButtonText("Collections", fixedWidth: CollectionsWidth))
            Find.WindowStack.Add(new CollectionsPage(page));
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator)
    {
        var constructor = AccessTools.Constructor(typeof(WidgetRow), [typeof(float), typeof(float), typeof(UIDirection), typeof(float), typeof(float)]);
        var endGroup = AccessTools.DeclaredMethod(typeof(Widgets), nameof(Widgets.EndGroup), Type.EmptyTypes);
        var row = generator.DeclareLocal(typeof(WidgetRow));
        var rows = 0;
        var groups = 0;
        foreach (var instruction in instructions)
        {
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
        if (rows != 1 || groups != 1)
            throw new InvalidOperationException("The native Mods bottom button row could not be located.");
    }
}
