using Majik.Core.CardText.Families;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Layers;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class RevealTopCastSecondEffects : ISecondEffectGames
{
    private const string Citation = "family:triggered(watched-event;Strange new worlds — Whenever ~ enters or attacks^ "
        + "reveal the top card of your library. You may cast that card without paying its mana cost if that spell's mana "
        + "value is equal to or less than the number of differently named lands you control. If it's a land card^ you "
        + "may put it onto the battlefield tapped. If that card is still on top of your library^ draw a card.)";

    private static readonly EffectDef.RevealTopCast Spock = new(RevealTopCastLimit.CountedMaximum,
        RevealTopCastFallback.DrawIfStillOnTop, new QuantityDef.InView(
            Quantity.DistinctNamesAmong(Selector.Permanents(ObjectFilter.Is(CardType.Land) & ObjectFilter.YouControl))),
        MayPutLandTapped: true);

    public IEnumerable<SecondEffectGame> Games =>
    [
        Game("other faces", ReadTime.Resolve, nameof(RevealTopCastInAGameTests.ProposedSpellFaceAndXDecideTheCast),
            [4, "Wear // Tear", 1, 1], "Wear // Tear", "Mountain", "Glorious Anthem", "Sol Ring"),
        Game("additional price", ReadTime.Pay, nameof(RevealTopCastInAGameTests.TheFreeCastStillPaysItsMandatoryDiscard),
            [2], "Cathartic Reunion", "Memnite", "Ornithopter"),
        Game("same object on top", ReadTime.Resolve, nameof(RevealTopCastInAGameTests.FallbackUsesAnOrdinaryDrawAndRequiresTheOriginalIncarnation),
            [4, true], "Lightning Bolt", "Mountain"),
        Game("draw replacement", ReadTime.Resolve, nameof(RevealTopCastInAGameTests.FallbackUsesAnOrdinaryDrawAndRequiresTheOriginalIncarnation),
            [2, false], "Lightning Bolt", "Mountain"),
        Game("land entry replacement", ReadTime.Resolve, nameof(RevealTopCastInAGameTests.TappedLandEntryDoesNotUseALandPlayAndOnlyAnUnmovedCardIsDrawn),
            [4, "redirect"], "Forest", "Lotus Cobra"),
    ];

    private static SecondEffectGame Game(string property, ReadTime time, string test, object[] row, params string[] helpers) =>
        new(new(TriggeredLineFamily.FamilyName, "operand/revealed top cast", property, time),
            RevealTopCastInAGameTests.Spock, Citation, "ability[0].Effect", Spock, typeof(RevealTopCastInAGameTests), test, row, helpers);
}
