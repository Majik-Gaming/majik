using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families.SpellInstructionRows;

/// <summary>"two cards unless you discard an artifact card": the number and the kind of a discard that one card of a kind
/// can stand in for (CR 608.2d, 701.9a), after its verb. The number is at least two.</summary>
internal static class DiscardUnlessWords
{
    internal static (int Count, ObjectFilter Kind)? Read(ReadOnlySpan<char> words, string unless)
    {
        var at = words.IndexOf(unless, StringComparison.Ordinal);
        if (at < 0 || CardCount.Read(words[..at]) is not (> 1 and var count)
            || DiscardKind.Read(words[(at + unless.Length)..]) is not { } kind) return null;
        return (count, kind);
    }

    internal static string? Words(int count, ObjectFilter? kind, string unless) =>
        count > 1 && kind is not null && CardCount.Words(count) is { } cards && DiscardKind.Words(kind) is { } words
            ? cards + unless + words : null;
}
