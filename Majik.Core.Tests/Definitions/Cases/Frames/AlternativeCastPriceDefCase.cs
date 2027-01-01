using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;

namespace Majik.Core.Tests.Definitions.Cases;

internal sealed class AlternativeCastPriceDefCase : FrameCase<AlternativeCastPriceDef>
{
    protected override AlternativeCastPriceDef Make() => new(PrintedAlternativeCostParser.TryParse(
        "You may pay 1 life and exile a blue card from your hand rather than pay this spell's mana cost.")!);

    protected override Shown<BuiltAbility> Built(AlternativeCastPriceDef frame) => frame.Price.Keyword switch
    {
        var keyword when TurnCastPrice.Of(keyword) is { } row => Shown<BuiltAbility>.Of(
        [
            BuiltAbility.Of<KeywordAbility>(marker => (marker.Keyword, marker.Parameter),
                (row.Kind, frame.Price.Mana.ToBraceString())),
            .. Brought(frame.Price.Keyword),
        ]),
        _ => Shown<BuiltAbility>.Nothing("CR 118.9: another way to cast the card, no ability of the built card."),
    };

    // CR 702.74a, 702.109a, 702.152a: what paying the price brings, as abilities of the permanent.
    private static BuiltAbility[] Brought(AlternativePriceKeyword? keyword) => keyword switch
    {
        AlternativePriceKeyword.Evoke => [BuiltAbility.Of<TriggeredAbility>(trigger => trigger.KeywordName, "Evoke")],
        AlternativePriceKeyword.Dash => [BuiltAbility.Of<ConditionalSelfGrant>(grant => grant.Text, "Dash: Haste")],
        AlternativePriceKeyword.Blitz =>
        [
            BuiltAbility.Of<ConditionalSelfGrant>(grant => grant.Text, "Blitz: Haste"),
            BuiltAbility.Of<TriggeredAbility>(trigger => trigger.KeywordName, "Blitz"),
        ],
        _ => [],
    };

    private static readonly CopyReading PriceAbilities = new("what its price brings",
        (copy, _) => copy.Abilities.Select(ability => ability switch
        {
            TriggeredAbility { KeywordName: "Evoke" or "Blitz" } trigger when ReferenceEquals(trigger.Source, copy) => trigger.KeywordName,
            ConditionalSelfGrant { Text: "Dash: Haste" or "Blitz: Haste" } grant => grant.Text,
            _ => null,
        }).Where(name => name is not null).Select(name => (object?)name));

    protected override Shown<CopySighting> OnACopy(AlternativeCastPriceDef frame) => frame.Price.Keyword switch
    {
        AlternativePriceKeyword.Evoke => Shown<CopySighting>.Of(new CopySighting(PriceAbilities, "Evoke")),
        AlternativePriceKeyword.Dash => Shown<CopySighting>.Of(new CopySighting(PriceAbilities, "Dash: Haste")),
        AlternativePriceKeyword.Blitz => Shown<CopySighting>.Of(new CopySighting(PriceAbilities, "Blitz: Haste", "Blitz")),
        _ => Shown<CopySighting>.Nothing("CR 707.10: a spell copy is not cast and its price is not chosen."),
    };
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
