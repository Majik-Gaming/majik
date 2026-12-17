using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly "This land enters tapped unless a player has N or less life." (CR 614.1d: a
/// replacement effect of the land's own, its condition checked as it enters, CR 614.12). The parameter is N, a
/// positive integer written without a leading zero; Self is "land". "A player" is any player still in the game
/// (CR 102.1, 800.4a), the land's controller among them.
/// <para>Read only on a land of one face, as a paragraph of its own that stands under no mode, level or chapter.
/// "You have", "each player has", "an opponent has", "fewer than N", "N or more" and a line with more words are
/// not this family's.</para>
/// </summary>
public sealed class EntersTappedUnlessPlayerLifeFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Land = "land";

    private static readonly Regex Shape = new(
        @"^This land enters tapped unless a player has (?<number>[1-9][0-9]*) or less life\.\z", RegexOptions.CultureInvariant);

    public EntersTappedUnlessPlayerLifeFamily() : base("enters-tapped-unless-a-player-life", "CR 614.1d", "CR 614.12", "CR 102.1")
    {
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#6489",
            Exclusions =
            [
                new ScenarioExclusion(Scenario.LastKnownInformation,
                    "CR 614.1d, 614.12: the replacement is the land's own and is applied as it enters, so no later "
                    + "resolution reads a source that could have left or changed"),
            ],
        };
    }

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        card is not null && LineText.HasOneFace(card) && LineText.IsA(card, "Land")
        && Shape.Match(text) is { Success: true } match && Number(match.Groups["number"].Value) is not null
        && LineText.UnconditionalParagraph(card, text) is not null
            ? new LineReading(Name, match.Groups["number"].Value, Land)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: Land, Rest: null } && Number(reading.Parameters) is not null
            ? $"This land enters tapped unless a player has {reading.Parameters} or less life."
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : Land;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(Ability(reading));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is EntersTappedUnlessDef { Condition: APlayerHasLifeAtMost { Life: > 0 } condition }
            ? new AbilitySourceCall($"WithAbility(new EntersTappedUnlessDef(new Effects.APlayerHasLifeAtMost({DefinitionLiterals.Number(condition.Life)})))")
            : null;

    /// <summary>The frame of a reading this family prints.</summary>
    public static EntersTappedUnlessDef Ability(LineReading reading) =>
        new(new APlayerHasLifeAtMost(Number(reading.Parameters)
            ?? throw new ArgumentException($"'{reading.Parameters}' is no life total.", nameof(reading))));

    // The canonical spelling of a positive integer, or null: no zero, sign, leading zero or overflow.
    private static int? Number(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && number > 0 && number.ToString(CultureInfo.InvariantCulture) == text
            ? number : null;
}
