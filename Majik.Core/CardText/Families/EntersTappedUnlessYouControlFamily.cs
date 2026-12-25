using System.Text.RegularExpressions;
using Majik.Core.CardData;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.CardText;

/// <summary>
/// "This land enters tapped unless you control a Mountain or a Plains." (CR 305.7, 614.1c): a check land. The
/// parameters are the two basic land types as printed: "Mountain or Plains". It counts the permanents its controller
/// controls with either type, the entering land never among them (CR 614.12); the types are subtypes, so a nonbasic
/// land that has one counts (CR 205.3i).
/// </summary>
public sealed class EntersTappedUnlessYouControlFamily()
    : WholeLineFamily("enters-tapped-unless-you-control", "CR 614.1c", "CR 305.6"), IAbilitySourceWriter
{
    private static readonly Regex Shape = new(
        @"^This land enters tapped unless you control an? (Plains|Island|Swamp|Mountain|Forest) or an? (Plains|Island|Swamp|Mountain|Forest)\.$",
        RegexOptions.CultureInvariant);

    private static readonly Regex Parameters = new(@"^(Plains|Island|Swamp|Mountain|Forest) or (Plains|Island|Swamp|Mountain|Forest)$", RegexOptions.CultureInvariant);

    private static readonly CardSubtype[] LandTypes =
        [CardSubtype.Plains, CardSubtype.Island, CardSubtype.Swamp, CardSubtype.Mountain, CardSubtype.Forest];

    protected override LineReading? ReadLine(string text, CardEntity? card) =>
        Shape.Match(text) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? new LineReading(Name, $"{m.Groups[1].Value} or {m.Groups[2].Value}")
            : null;

    protected override string? PrintLine(LineReading reading) =>
        Parameters.Match(reading.Parameters) is { Success: true } m && m.Groups[1].Value != m.Groups[2].Value
            ? $"This land enters tapped unless you control {LineText.Article(m.Groups[1].Value)} {m.Groups[1].Value} or {LineText.Article(m.Groups[2].Value)} {m.Groups[2].Value}."
            : null;

    public override Seq<AbilityDef>? Define(LineReading reading)
    {
        if (TryRender(reading) is null) return null;

        var types = Parameters.Match(reading.Parameters);
        return Seq.Of<AbilityDef>(Ability(Enum.Parse<CardSubtype>(types.Groups[1].Value), Enum.Parse<CardSubtype>(types.Groups[2].Value)));
    }

    /// <summary>The frame of a check land that names these two types, in this order.</summary>
    public static EntersTappedUnlessDef Ability(CardSubtype first, CardSubtype second) =>
        new(new PermanentsControlled(CountedControl.You, 1, ObjectFilter.Is(first) | ObjectFilter.Is(second)));

    AbilitySourceCall? IAbilitySourceWriter.TryWriteAbility(AbilityDef ability, string cardName)
    {
        if (ability is not EntersTappedUnlessDef
            {
                Condition: PermanentsControlled { Whose: CountedControl.You, AtMost: false, Count: 1 } condition,
            }
            || !LandTypes.Any(first => LandTypes.Any(second =>
                first != second && condition.Filter == (ObjectFilter.Is(first) | ObjectFilter.Is(second))))) return null;

        var filter = TargetSpecSource.WriteFilter(condition.Filter)!;
        return AbilitySourceCall.Needing(
            $"WithAbility(new EntersTappedUnlessDef(new Effects.PermanentsControlled(Effects.CountedControl.You, 1, {filter})))",
            "Majik.Core.Targeting", "Majik.Core.Cards.Types");
    }
}
