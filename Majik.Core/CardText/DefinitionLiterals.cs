using System.Globalization;

namespace Majik.Core.CardText;

/// <summary>
/// The spelling of values in a generated definition (#6076): a string as a C# literal, a number with the invariant
/// culture, and a reference to the card's own name. A family's writer uses these so every family writes a literal the
/// same way, whatever the machine's culture.
/// </summary>
internal static class DefinitionLiterals
{
    /// <summary>A C# string literal of <paramref name="text"/>.</summary>
    internal static string Literal(string text) =>
        "\"" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";

    /// <summary>A number as the invariant culture writes it, with its sign.</summary>
    internal static string Number(int? value) => value!.Value.ToString(CultureInfo.InvariantCulture);

    /// <summary>The argument that names <paramref name="reference"/>, the words a printed line uses for the card, on the
    /// card <paramref name="cardName"/>: nothing for none, <c>CardName</c> for the whole name, <c>CardName[..n]</c> for a
    /// prefix of it, else a literal.</summary>
    internal static string SelfReference(string? reference, string cardName)
    {
        if (reference is null) return "";
        if (reference == cardName) return "CardName";
        if (cardName.StartsWith(reference, StringComparison.Ordinal)) return $"CardName[..{Number(reference.Length)}]";
        return Literal(reference);
    }
}
