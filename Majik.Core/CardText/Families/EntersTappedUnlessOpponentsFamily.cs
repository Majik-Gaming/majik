using System.Globalization;
using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// A printed line that is wholly "This land enters tapped unless … [number] or more …." with a condition about your
/// opponents (CR 614.1d: a replacement effect of the land's own, its condition checked as it enters, CR 614.12). One
/// family for each wording; the parameter is the number, two to twenty, printed as a word. Self is "land".
/// <para>Read only on a land of one face, as a paragraph of its own that stands under no mode, level or chapter.
/// "An opponent", "each opponent", "or fewer" and a line with more words are not these families'.</para>
/// </summary>
public abstract class EntersTappedUnlessAboutOpponentsFamily : WholeLineFamily, IAbilitySourceWriter
{
    private const string Land = "land";
    private const string Before = "This land enters tapped unless ";

    private readonly string _subject;
    private readonly string _noun;
    private readonly Regex _shape;

    /// <param name="subject">The words before the number: "you have".</param>
    /// <param name="noun">The words after "or more": "opponents".</param>
    private protected EntersTappedUnlessAboutOpponentsFamily(string name, string subject, string noun)
        : base(name, "CR 614.1d", "CR 614.12", "CR 102.2", "CR 800.4a")
    {
        _subject = subject;
        _noun = noun;
        _shape = new Regex($@"^{Before}{subject} (?<number>[a-z]+) or more {noun}\.\z", RegexOptions.CultureInvariant);
        Info = Info with
        {
            Form = ProofForm.Scenarios,
            Item = "Majik-Gaming/majik#6519",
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
        && _shape.Match(text) is { Success: true } match
        && Array.IndexOf(KeywordActionLineFamily.Words, match.Groups["number"].Value) is var number && IsRead(number)
        && LineText.UnconditionalParagraph(card, text) is not null
            ? new LineReading(Name, number.ToString(CultureInfo.InvariantCulture), Land)
            : null;

    protected override string? PrintLine(LineReading reading) =>
        reading is { Self: Land, Rest: null } && Number(reading.Parameters) is { } number
            ? $"{Before}{_subject} {KeywordActionLineFamily.Words[number]} or more {_noun}."
            : null;

    protected override string? SelfOf(CardEntity? card) => card is null ? null : Land;

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null : Seq.Of<AbilityDef>(Ability(reading));

    /// <summary>The frame of a reading this family prints.</summary>
    public EntersTappedUnlessDef Ability(LineReading reading) =>
        new(Condition(Number(reading.Parameters)
            ?? throw new ArgumentException($"'{reading.Parameters}' is no number this family reads.", nameof(reading))));

    /// <summary>What the line asks for, with this number.</summary>
    public abstract EntersUntappedCondition Condition(int number);

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName) =>
        ability is EntersTappedUnlessDef frame ? Write(frame.Condition) : null;

    /// <summary>The source of the frame, when its condition is this family's with a number it reads.</summary>
    private protected abstract AbilitySourceCall? Write(EntersUntappedCondition condition);

    private protected static bool IsRead(int number) => number >= 2 && number < KeywordActionLineFamily.Words.Length;

    // The canonical spelling of a number the family reads, or null.
    private static int? Number(string text) =>
        int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var number)
        && IsRead(number) && number.ToString(CultureInfo.InvariantCulture) == text
            ? number : null;
}

/// <summary>"This land enters tapped unless you have two or more opponents."</summary>
public sealed class EntersTappedUnlessOpponentCountFamily()
    : EntersTappedUnlessAboutOpponentsFamily("enters-tapped-unless-opponent-count", "you have", "opponents")
{
    public override EntersUntappedCondition Condition(int number) => new OpponentsAtLeast(number);

    private protected override AbilitySourceCall? Write(EntersUntappedCondition condition) =>
        condition is OpponentsAtLeast { Count: var count } && IsRead(count)
            ? new AbilitySourceCall($"WithAbility(new EntersTappedUnlessDef(new Effects.OpponentsAtLeast({DefinitionLiterals.Number(count)})))")
            : null;
}

/// <summary>"This land enters tapped unless your opponents control eight or more lands."</summary>
public sealed class EntersTappedUnlessOpponentsLandsFamily()
    : EntersTappedUnlessAboutOpponentsFamily("enters-tapped-unless-opponents-lands", "your opponents control", "lands")
{
    private static readonly ObjectFilter Lands = ObjectFilter.Is(CardType.Land);

    public override EntersUntappedCondition Condition(int number) =>
        new PermanentsControlled(CountedControl.YourOpponents, number, Lands);

    private protected override AbilitySourceCall? Write(EntersUntappedCondition condition)
    {
        if (condition is not PermanentsControlled { Whose: CountedControl.YourOpponents, AtMost: false } counted
            || !IsRead(counted.Count) || counted.Filter != Lands) return null;

        return AbilitySourceCall.Needing(
            "WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled(Effects.CountedControl.YourOpponents, "
            + $"{DefinitionLiterals.Number(counted.Count)}, {TargetSpecSource.WriteFilter(counted.Filter)!})))",
            "Majik.Core.Targeting", "Majik.Core.Cards.Types");
    }
}
