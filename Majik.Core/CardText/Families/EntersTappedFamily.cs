using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly "This [permanent] enters tapped." or "[Own name] enters tapped." (CR 614.1c: a
/// replacement effect of the permanent's own, CR 614.12). The first wording says "land", "artifact", "creature",
/// "enchantment" or "permanent" by the permanent's own kind: its parameter is "this" and <see cref="LineReading.Self"/>
/// the noun. The second uses the card's full or shortened name (CR 201.5c) and is read only on a
/// one-face card, as a paragraph of its own that stands under no mode, level or chapter: its parameter is "name" and
/// <see cref="LineReading.Self"/> the card's own mark. A condition ("… unless you control two or fewer other lands.",
/// "If you control two or more other lands, …") is not this family's.
/// </summary>
public sealed class EntersTappedFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string This = "this";
    private const string Named = "name";

    private static readonly string[] Kinds = ["land", "artifact", "creature", "enchantment", "permanent"];

    private static readonly Regex Shape = new(
        @"^This (?<kind>land|artifact|creature|enchantment|permanent) enters tapped\.\z", RegexOptions.CultureInvariant);

    private static readonly string OwnLine = $"{OwnName} enters tapped.";

    public EntersTappedFamily() : base("enters-tapped", "CR 614.1c", "CR 614.12")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#6519",
            Partitions = ["land", "artifact", "creature", "own name"],
            Exclusions =
            [
                new ScenarioExclusion(Scenario.LastKnownInformation,
                    "CR 614.1c, 614.12: the replacement is the permanent's own and is applied as it enters, so no later "
                    + "resolution reads a source that could have left or changed"),
            ],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card)
    {
        if (Shape.Match(text) is { Success: true } m) return new LineReading(Name, This, m.Groups["kind"].Value);
        // The normalizer accepts type references too. This branch requires a printed name.
        return card is not null && LineText.FaceEntity(card, null) is not null
            && !card.Name.Contains(" // ", StringComparison.Ordinal)
            && !LineText.IsA(card, "Instant") && !LineText.IsA(card, "Sorcery")
            && text != OwnLine && !text.StartsWith("this ", StringComparison.OrdinalIgnoreCase)
            && Normalised(text, card) == OwnLine && LineText.UnconditionalParagraph(card, text) is not null
                ? new LineReading(Name, Named, OwnName) : null;
    }

    protected override string? PrintLine(LineReading reading) => reading.Rest is not null ? null
        : reading is { Parameters: This, Self: { } kind } && Kinds.Contains(kind) ? $"This {kind} enters tapped."
        : reading is { Parameters: Named, Self: OwnName } ? OwnLine
        : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null
        : LineText.IsA(card, "Land") ? "land" : LineText.IsA(card, "Creature") ? "creature"
        : LineText.IsA(card, "Artifact") ? "artifact" : LineText.IsA(card, "Enchantment") ? "enchantment" : "permanent";

    /// <summary>A citation of the second wording is the card's own mark, whatever its kind.</summary>
    protected override LineReading? UnciteCore(string citation, CardEntity? card = null) =>
        citation == $"{CardRecords.FamilyProofPrefix}{Name}({Named})"
            ? new LineReading(Name, Named, OwnName)
            : base.UnciteCore(citation, card);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is not null ? Seq.Of<AbilityDef>(new EntersTappedDef()) : null;

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is EntersTappedDef ? new AbilitySourceCall("WithAbility(new EntersTappedDef())") : null;
}
