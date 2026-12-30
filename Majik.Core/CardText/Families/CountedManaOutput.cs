using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;
using Majik.Core.ValueObjects;

namespace Majik.Core.CardText.Families;

/// <summary>"{G} for each Elf you control": one mana of a type for each permanent counted, as the ability resolves
/// (CR 106.1, 605.3b, 608.2h). A count of anything but the battlefield is not read: a payment cannot foresee it.</summary>
internal readonly record struct CountedManaOutput(string Letter, string Noun)
{
    private const string Each = " for each ";

    private static readonly Regex Shape = new(@"^\{(?<letter>[WUBRGC])\}" + Each + @"(?<noun>[^.;]+)\z",
        RegexOptions.CultureInvariant);

    internal static CountedManaOutput? Read(string text)
    {
        if (Shape.Match(text) is not { Success: true } match) return null;
        var read = new CountedManaOutput(match.Groups["letter"].Value, match.Groups["noun"].Value);
        return read.Amount is null ? null : read;
    }

    /// <summary>The output of a record's count, or null when no printed words make that record.</summary>
    internal static CountedManaOutput? Of(CountedTapManaDef counted)
    {
        if (counted is not { Type: { } type, Amount: QuantityDef.InView { Expression: var expression } amount }
            || ManaRead.BattlefieldCount(amount) is null
            || (CountNoun.Print(expression, plural: false, asItResolves: true)
                ?? CountNoun.Print(expression, plural: false)) is not { } noun) return null;
        var letter = "WUBRGC".Select(c => c.ToString()).FirstOrDefault(c => TypeOf(c) == type);
        return letter is null ? null
            : Read(new CountedManaOutput(letter, noun).Print()) is { } output && output.Define() == counted ? output : null;
    }

    internal string Print() => "{" + Letter + "}" + Each + Noun;

    private QuantityDef? Amount =>
        (CountNoun.Read(Noun, plural: false, asItResolves: true) ?? Defenders(Noun)) is { } count
            && CountNoun.BattlefieldGroup(count) is not null
            ? new QuantityDef.InView(count) : null;

    // CR 702.3a, 605.3b. This mana game counts creatures with defender as the ability resolves.
    private static Quantity? Defenders(string noun) => CountNoun.Read(noun, plural: false) is Quantity.CountOf
    {
        Selector: ZoneSelector { Filter: ObjectFilter.And(ObjectFilter.And(ObjectFilter.HasCardType(CardType.Creature),
            ObjectFilter.ControlledByYou), ObjectFilter.WithKeyword("defender")) },
    } count ? count : null;

    internal CountedTapManaDef Define() => new(Amount!, TypeOf(Letter));

    /// <summary>The <c>Counted:</c> argument of <see cref="TapManaDef"/> and the namespaces it needs.</summary>
    internal AbilitySourceCall? Write(string cardName, Func<string, string> call)
    {
        var writer = new DefinitionSourceWriter(cardName);
        return Amount!.SourceIn(writer) is { } source
            ? AbilitySourceCall.Needing(call($"Counted: new({source}, Majik.Core.ValueObjects.ManaColor.{TypeOf(Letter)})"),
                [.. writer.Namespaces])
            : null;
    }

    private static ManaColor TypeOf(string letter) => letter switch
    {
        "W" => ManaColor.White,
        "U" => ManaColor.Blue,
        "B" => ManaColor.Black,
        "R" => ManaColor.Red,
        "G" => ManaColor.Green,
        _ => ManaColor.Colorless,
    };
}
