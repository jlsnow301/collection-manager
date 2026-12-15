using System.Collections.Generic;

namespace Collections;

internal static class AddonsDragIndices
{
    internal static int NativeRow<T>((List<T> Visible, List<T> Native) lists, int row)
    {
        if (ReferenceEquals(lists.Visible, lists.Native))
            return row;

        return (uint)row < (uint)lists.Visible.Count ? lists.Native.IndexOf(lists.Visible[row]) : -1;
    }

    internal static int NativeSlot<T>((List<T> Visible, List<T> Native) lists, int slot)
    {
        if (ReferenceEquals(lists.Visible, lists.Native))
            return slot;

        if ((uint)slot > (uint)lists.Visible.Count)
            return -1;

        if (lists.Visible.Count == 0)
            return lists.Native.Count;

        var anchor = NativeRow(lists, slot == 0 ? 0 : slot - 1);

        return anchor < 0 || slot == 0 ? anchor : anchor + 1;
    }
}
