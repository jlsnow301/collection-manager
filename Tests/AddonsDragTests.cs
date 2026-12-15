using System.Collections.Generic;
using FluentAssertions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using static Collections.AddonsDragIndices;

namespace Collections.Tests;

[TestClass]
public sealed class AddonsDragTests
{
    [TestMethod]
    [DataRow(2, 0, "CAB")]
    [DataRow(0, 2, "BAC")]
    [DataRow(0, 3, "BCA")]
    [DataRow(2, 1, "ACB")]
    public void ReorderingSkipsHiddenRowsInBothDirections(int from, int to, string order)
    {
        List<char> visible = ['A', 'B', 'C'];
        List<char> native = ['x', 'A', 'y', 'B', 'z', 'C', 'w'];
        var row = NativeRow((visible, native), from);
        var slot = NativeSlot((visible, native), to);
        native.Insert(slot, native[row]);
        native.RemoveAt(row < slot ? row : row + 1);
        native.FindAll(char.IsUpper).Should().Equal(order);
        native.FindAll(char.IsLower).Should().Equal("xyzw");
        native[0].Should().Be('x');
        native[^1].Should().Be('w');
    }

    [TestMethod]
    public void MovingBetweenListsUsesTheSourceRowAndDestinationAnchor()
    {
        (List<int> Visible, List<int> Native) disabled = ([2, 4], [1, 2, 3, 4]);
        (List<int> Visible, List<int> Native) enabled = ([6, 8], [5, 6, 7, 8]);
        var row = NativeRow(disabled, 1);
        var slot = NativeSlot(enabled, 1);
        enabled.Native.Insert(slot, disabled.Native[row]);
        disabled.Native.RemoveAt(row);
        enabled.Native.Should().Equal(5, 6, 4, 7, 8);
        disabled.Native.Should().Equal(1, 2, 3);
        enabled.Visible.Insert(1, 4);
        NativeRow(enabled, 1).Should().Be(2);
    }

    [TestMethod]
    public void EmptyDestinationAppendsAndMissingAnchorsRejectTheDrop()
    {
        (List<int> Visible, List<int> Native) lists = ([], [1, 2]);
        NativeSlot(lists, 0).Should().Be(2);
        NativeRow(lists, 0).Should().Be(-1);
        NativeSlot(lists, 1).Should().Be(-1);
        lists.Visible.Add(3);
        NativeSlot(lists, 1).Should().Be(-1);
        NativeRow(lists, -1).Should().Be(-1);
    }
}
