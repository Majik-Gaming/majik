using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Targeting;

namespace Majik.Core.Api.Tests.Families.SecondEffects.Games;

internal sealed class SacrificeReturnFromGraveyardSecondEffects : ISecondEffectGames
{
    public IEnumerable<SecondEffectGame> Games =>
    [
        new(new("spell-instruction", "operand/graveyard group", "zone identity", ReadTime.Resolve),
            "The Promise of Kahless",
            "family:spell-instruction(sacrifice-return-from-graveyard;you may sacrifice a Klingon or Warrior. If you do%2C "
            + "return all other Klingon and Warrior creature cards from your graveyard to the battlefield)",
            "spell.Effect.Then.Who",
            new Affected.YourGraveyardCards(ObjectFilter.Is(CardType.Creature)
                & (ObjectFilter.Is(CardSubtype.Klingon) | ObjectFilter.Is(CardSubtype.Warrior)), ExceptSacrificed: true),
            typeof(SacrificeReturnFromGraveyardInAGameTests),
            nameof(SacrificeReturnFromGraveyardInAGameTests.EachCopyExcludesOnlyItsOwnPayment),
            [4], ["Goblin Piker", "Woodland Changeling", ScenarioKit.SpellCopier]),
    ];
}
