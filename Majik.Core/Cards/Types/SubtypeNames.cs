using System.Collections.Frozen;

namespace Majik.Core.Cards.Types;

/// <summary>CR 205.3. A subtype's printed label can include punctuation or a space.</summary>
public static class SubtypeNames
{
    public static string Printed(CardSubtype subtype) => subtype switch
    {
        CardSubtype.AssemblyWorker => "Assembly-Worker",
        CardSubtype.Ctan => "C'tan",
        CardSubtype.ElAurian => "El-Aurian",
        CardSubtype.JemHadar => "Jem'Hadar",
        CardSubtype.Nakuhl => "Na'kuhl",
        CardSubtype.PowerPlant => "Power-Plant",
        CardSubtype.Shiar => "Shi'ar",
        CardSubtype.TimeLord => "Time Lord",
        CardSubtype.Urzas => "Urza's",
        CardSubtype.VauNAkat => "Vau-N'Akat",
        _ => subtype.ToString(),
    };

    // Enum.TryParse also accepts numbers and combines comma-separated names.
    // Only a printed label or a single enum name denotes a subtype.
    private static readonly FrozenDictionary<string, CardSubtype> ByLabel =
        Enum.GetValues<CardSubtype>()
            .SelectMany(subtype => new[] { Printed(subtype), subtype.ToString() }
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Select(label => (Label: label, Subtype: subtype)))
            .ToFrozenDictionary(pair => pair.Label, pair => pair.Subtype, StringComparer.OrdinalIgnoreCase);

    public static bool TryParse(string word, out CardSubtype subtype) =>
        ByLabel.TryGetValue(word.Replace('’', '\''), out subtype);
}
