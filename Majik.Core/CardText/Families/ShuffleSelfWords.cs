using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.CardText.Families;

/// <summary>"Shuffle Green Sun's Zenith into its owner's library": the last instruction of a spell that puts itself there
/// (CR 201.5, 608.2n, 701.24c). The record is the library placement of the source.</summary>
internal static class ShuffleSelfWords
{
    private const string Shuffle = "shuffle ";
    private const string Into = " into its owner's library";

    internal static EffectDef.PutIntoLibrary? Read(Phrase words)
    {
        var text = words.Text;
        if (text.Length <= Shuffle.Length + Into.Length || !text.AsSpan(1).StartsWith(Shuffle.AsSpan(1), StringComparison.Ordinal)
            || !text.EndsWith(Into, StringComparison.Ordinal)) return null;
        var name = text[Shuffle.Length..^Into.Length];
        return SelfReference.IsWholeReference(name, words.Card)
            ? new EffectDef.PutIntoLibrary(new Affected.ThisObject(name), new LibraryPlace(LibraryPosition.Shuffled))
            : null;
    }

    internal static string? Write(EffectDef step) => Is(step)
        ? Shuffle + ((Affected.ThisObject)((EffectDef.PutIntoLibrary)step).Who).PrintedReference + Into
        : null;

    internal static bool Is(EffectDef step) => step is EffectDef.PutIntoLibrary
        { Who: Affected.ThisObject { PrintedReference: not null }, Where.Position: LibraryPosition.Shuffled };
}
