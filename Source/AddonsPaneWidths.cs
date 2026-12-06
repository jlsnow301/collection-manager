using System;

namespace Collections;

internal sealed class AddonsPaneWidths
{
    internal const float Gap = 12;
    private const float Minimum = 210;
    private float firstShare = 1f / 3;
    private float secondShare = 2f / 3;

    internal (float First, float Second) Get(float width)
    {
        var available = width - Gap * 2;
        var minimum = Math.Min(Minimum, available / 3);
        var first = Math.Clamp(available * firstShare, minimum, Math.Max(minimum, available - 2 * minimum));
        var second = Math.Clamp(available * secondShare, first + minimum, Math.Max(first + minimum, available - minimum));
        return (first, second);
    }

    internal void Move(float width, int divider, float position)
    {
        var available = width - Gap * 2;
        if (available <= 3 * Minimum)
            return;
        var (first, second) = Get(width);
        if (divider == 1)
        {
            firstShare = Math.Clamp(position, Minimum, second - Minimum) / available;
            secondShare = second / available;
        }
        else
        {
            secondShare = Math.Clamp(position, first + Minimum, available - Minimum) / available;
            firstShare = first / available;
        }
    }
}
