using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class HoldLethalCastEffect() : CastHold(140)
{
    internal override bool Holds(ref CastHoldQuestion cast)
        => LifeLossRule.RefusesCast(cast.Game, cast.Self, cast.Card, SpellOf(cast.Game, cast.Card),
            free: cast.Alternative is not (null or IFaceCastCost), alternative: cast.Alternative);

    // A permanent's effects are on its abilities. A spell's are in its definition.
    private static SpellDefinition? SpellOf(GameContext game, ICard card) =>
        CurrentCharacteristics.HasType(card, CardType.Instant) || CurrentCharacteristics.HasType(card, CardType.Sorcery)
            ? game.SpellDefinitions?.Invoke(card, game.Self)
            : null;
}
