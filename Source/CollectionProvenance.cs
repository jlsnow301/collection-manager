using System.Text.RegularExpressions;

namespace Collections;

internal static class CollectionProvenance
{
    private static readonly Regex InlineSeparators = new(@"[<>\p{Cc}\p{Cf}\p{Zl}\p{Zp}]+");

    internal static string InlineText(string text) => InlineSeparators.Replace(text, " ").Trim();

    internal static string Nested(WorkshopCollection parent, bool followed) =>
        $"Suggestion: nested in {(followed ? "a collection you follow" : "this collection")} — {InlineText(parent.Title)} (Workshop {parent.Id})";
}
