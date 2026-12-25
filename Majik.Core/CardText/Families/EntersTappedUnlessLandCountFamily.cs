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
/// "This land enters tapped unless you control two or more other lands." (CR 614.1c): a fast, slow or battle land.
/// One family for each threshold wording; the parameter is the number, 2 to 5.
/// </summary>
public abstract class EntersTappedUnlessLandCountFamily(string name, string what) : WholeLineFamily(name, "CR 614.1c", "CR 305.6")
{
    private static readonly Regex Shape = new(
        @"^This land enters tapped unless you control (two|three|four|five) (or more other lands|or fewer other lands|or more basic lands)\.$",
        RegexOptions.CultureInvariant);

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Shape.Match(text) is { Success: true } m && m.Groups[2].Value == what
            ? new LineReading(Name, LineText.NumberOf(m.Groups[1].Value).ToString(CultureInfo.InvariantCulture))
            : null;

    protected override string? PrintLine(LineReading reading) =>
        int.TryParse(reading.Parameters, NumberStyles.None, CultureInfo.InvariantCulture, out var n)
        && n is >= 2 and <= 5 && n.ToString(CultureInfo.InvariantCulture) == reading.Parameters
            ? $"This land enters tapped unless you control {LineText.NumberWord(n)} {what}."
            : null;
}

/// <summary>
/// "... unless you control N or more other lands." and "... N or fewer other lands." as one definition form: your own
/// lands are counted, the entering one never among them (CR 614.12), with <paramref name="atMost"/> the only difference.
/// </summary>
public abstract class EntersTappedUnlessOtherLandsFamily(string name, string what, bool atMost)
    : EntersTappedUnlessLandCountFamily(name, what), IAbilitySourceWriter
{
    private static readonly ObjectFilter Lands = ObjectFilter.Is(CardType.Land);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null
            : Seq.Of<AbilityDef>(new EntersTappedUnlessDef(new PermanentsControlled(CountedControl.You,
                int.Parse(reading.Parameters, CultureInfo.InvariantCulture), Lands, atMost)));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not EntersTappedUnlessDef
            {
                Condition: PermanentsControlled { Whose: CountedControl.You, Count: >= 2 and <= 5 } condition,
            }
            || condition.AtMost != atMost || condition.Filter != Lands) return null;

        var filter = TargetSpecSource.WriteFilter(condition.Filter)!;
        return AbilitySourceCall.Needing(
            "WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled(Effects.CountedControl.You, "
            + $"{DefinitionLiterals.Number(condition.Count)}, {filter}{(atMost ? ", AtMost: true" : "")})))",
            "Majik.Core.Targeting", "Majik.Core.Cards.Types");
    }
}

/// <summary>"... unless you control two or more other lands." (a slow land).</summary>
public sealed class EntersTappedUnlessMoreOtherLandsFamily()
    : EntersTappedUnlessOtherLandsFamily("enters-tapped-unless-more-other-lands", "or more other lands", atMost: false);

/// <summary>"... unless you control two or fewer other lands." (a fast land).</summary>
public sealed class EntersTappedUnlessFewerOtherLandsFamily()
    : EntersTappedUnlessOtherLandsFamily("enters-tapped-unless-fewer-other-lands", "or fewer other lands", atMost: true);

/// <summary>"... unless you control two or more basic lands." (a battle land).</summary>
public sealed class EntersTappedUnlessBasicLandsFamily()
    : EntersTappedUnlessLandCountFamily("enters-tapped-unless-basic-lands", "or more basic lands"), IAbilitySourceWriter
{
    private static readonly ObjectFilter BasicLands = ObjectFilter.Is(CardType.Land) & ObjectFilter.Is(CardSupertype.Basic);

    public override Seq<AbilityDef>? Define(LineReading reading) =>
        TryRender(reading) is null ? null
            : Seq.Of<AbilityDef>(new EntersTappedUnlessDef(new PermanentsControlled(CountedControl.You,
                int.Parse(reading.Parameters, CultureInfo.InvariantCulture), BasicLands)));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not EntersTappedUnlessDef
            {
                Condition: PermanentsControlled { Whose: CountedControl.You, AtMost: false, Count: >= 2 and <= 5 } condition,
            }
            || condition.Filter != BasicLands) return null;

        var filter = TargetSpecSource.WriteFilter(condition.Filter)!;
        return AbilitySourceCall.Needing(
            "WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled(Effects.CountedControl.You, "
            + $"{DefinitionLiterals.Number(condition.Count)}, {filter})))",
            "Majik.Core.Targeting", "Majik.Core.Cards.Types");
    }
}
