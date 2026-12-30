using Majik.Core.Api.Tests.GeneratedDefinitions;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Keywords;
using Majik.Core.Targeting;
using Majik.TestSupport;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class RevealSearchAndPlaySecondEffects : ISecondEffectGames
{
    private const string NamedSearch =
        "family:simple-activation(named-exile-search;{2}%2C {T}%2C Exile The Stone Brain: Choose a card name. "
        + "Search target opponent's graveyard%2C hand%2C and library for up to four cards with that name and exile them. "
        + "That player shuffles%2C then draws a card for each card exiled from their hand this way. Activate only as a sorcery.)";

    private static EffectDef StoneBrain => RequiredCard.Definition("The Stone Brain").Faces[0]
        .Abilities.OfType<ActivatedAbilityDef>().Single().Effect;

    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "operand/revealed hand", "zone replacement", ReadTime.Resolve), "Duress",
            "family:spell-instruction(revealed-hand;target opponent reveals their hand. You choose a noncreature%2C nonland card from it. That player discards that card)",
            "spell.Effect", new EffectDef.ChooseFromRevealedHand(0, !ObjectFilter.Is(CardType.Creature) & !ObjectFilter.Is(CardType.Land), HandCardGoes.Discard),
            typeof(RevealedHandSpellProofTests), nameof(RevealedHandSpellProofTests.Replacement), [], ["Rest in Peace"]),
        new(new("triggered", "operand/play permission", "zone identity", ReadTime.Expiry), "Containment Construct",
            "family:triggered(watched-event;Whenever you discard a card^ you may exile that card from your graveyard. If you do^ you may play that card this turn.)",
            "ability[0].Effect", new EffectDef.PermitPlay(Referent.DiscardedCard, ExilePlayExpiry.EndOfTurn),
            typeof(PerCardDiscardTriggersInAGameTests), nameof(PerCardDiscardTriggersInAGameTests.Construct_AMadnessDiscard_FindsTheCardOnlyAfterTheMadnessAbility),
            [true], ["Fiery Temper"]),
        new(new("simple-activation", "operand/target zones", "zone replacement", ReadTime.Resolve), "The Stone Brain",
            NamedSearch, "ability[0].Effect", StoneBrain, typeof(NamedExileSearchInAGameTests),
            nameof(NamedExileSearchInAGameTests.TheStoneBrain_ChoosesAtMostFourAndOnlyDrawsForHandCardsThatReachedExile), [4], ["Lightning Bolt"]),
        new(new("simple-activation", "amount/cards actually exiled from the hand", "zone replacement", ReadTime.Resolve), "The Stone Brain",
            NamedSearch, "ability[0].Effect.Then.Count", new QuantityDef.ExiledFromHandThisWay(), typeof(NamedExileSearchInAGameTests),
            nameof(NamedExileSearchInAGameTests.TheStoneBrain_ChoosesAtMostFourAndOnlyDrawsForHandCardsThatReachedExile), [4], ["Lightning Bolt"]),
    ];
}
