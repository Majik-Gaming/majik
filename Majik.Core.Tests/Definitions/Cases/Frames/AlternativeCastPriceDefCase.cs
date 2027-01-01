using Majik.Core.Abilities;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AlternativeCastPriceDefCase : FrameCase<AlternativeCastPriceDef>
{
    protected override AlternativeCastPriceDef Make() => new(PrintedAlternativeCostParser.TryParse(
        "You may pay 1 life and exile a blue card from your hand rather than pay this spell's mana cost.")!);

    protected override Shown<BuiltAbility> Built(AlternativeCastPriceDef frame) => frame.Price.Keyword switch
    {
        var keyword when TurnCastPrice.Of(keyword) is { } row => Shown<BuiltAbility>.Of(
            BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter),
                (row.Kind, frame.Price.Mana.ToBraceString()))),
        AlternativePriceKeyword.Evoke => Shown<BuiltAbility>.Of(
            BuiltAbility.Of<KeywordAbility>(marker => marker.Keyword, "Evoke"),
            BuiltAbility.Of<TriggeredAbility>(trigger => trigger.KeywordName, "Evoke")),
        _ => Shown<BuiltAbility>.Nothing("CR 118.9: another way to cast the card, no ability of the built card."),
    };

    private static readonly CopyReading EvokeTriggers = new("its own evoke sacrifice triggers",
        (copy, _) => copy.Abilities.OfType<TriggeredAbility>()
            .Where(trigger => trigger.KeywordName == "Evoke" && ReferenceEquals(trigger.Source, copy))
            .Select(trigger => (object?)trigger.KeywordName));

    protected override Shown<CopySighting> OnACopy(AlternativeCastPriceDef frame) =>
        frame.Price.Keyword == AlternativePriceKeyword.Evoke
            ? Shown<CopySighting>.Of(new CopySighting(EvokeTriggers, "Evoke"))
            : Shown<CopySighting>.Nothing("CR 707.10: a spell copy is not cast and its price is not chosen.");
}

internal sealed class PrintedAlternativeCostSpecCase : RecordCase<PrintedAlternativeCostSpec>
{
    protected override PrintedAlternativeCostSpec Make() => PrintedAlternativeCostParser.TryParse(
        "If you control a Swamp, you may pay 4 life rather than pay this spell's mana cost.")!;
}

internal sealed class AlternativeCostPartCase : RecordCase<AlternativeCostPart>
{
    protected override AlternativeCostPart Make() =>
        new(AlternativeCostAction.Sacrifice, 2, new AlternativeCostFilter(Subtypes: Seq.Of(CardSubtype.Mountain)), "sacrifice two Mountains");
}

internal sealed class AlternativeCostFilterCase : RecordCase<AlternativeCostFilter>
{
    protected override AlternativeCostFilter Make() => new(Type: CardType.Creature, Nontoken: true);
}
