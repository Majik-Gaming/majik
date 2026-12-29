using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents.BotPolicies;

// CR 601.2f. Compare prices through the same quote as casting. Only the acting seat's
// hand and opposing cards currently visible to it can contribute to the comparison.
internal sealed class StaticSpellPrice() : CastHold(88, 88)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        if (cast.Card is not Permanent source || !Has(source, CostOperation.Increase)) return false;
        var own = Burden(cast.Game, cast.Self, cast.Self, source);
        if (own <= 0) return false;
        foreach (var foe in cast.Game.AllPlayers)
        {
            if (!foe.IsInGame || ReferenceEquals(foe, cast.Self)
                || cast.Self.Game?.AreOpponents(cast.Self.Id, foe.Id) == false) continue;
            own -= Burden(cast.Game, cast.Self, foe, source);
            if (own <= 0) return false;
        }
        return true;
    }

    private static int Burden(GameContext game, Player viewer, Player caster, ICard source)
    {
        var rise = 0;
        var hand = caster.Zones.Hand.CardsView;
        for (var i = 0; i < hand.Count; i++)
        {
            var card = hand[i];
            if (ReferenceEquals(card, source) || caster != viewer && !HiddenZoneReveals.IsPubliclyRevealed(card)
                || CurrentCharacteristics.HasType(card, CardType.Land)) continue;
            rise += Forecast(game, caster, card, null, source).CheapestTotal - Forecast(game, caster, card, null, null).CheapestTotal;
        }
        return rise;
    }

    internal static bool Has(Permanent card, CostOperation operation) =>
        card.MayHaveAbility(operation == CostOperation.Increase
            ? static ability => ability is CostModifierAbility { Definition: { ForecastsOnEntry: true, Operation: CostOperation.Increase } }
            : static ability => ability is CostModifierAbility { Definition: { ForecastsOnEntry: true, Operation: CostOperation.Reduce } });

    internal static ManaCost Forecast(GameContext game, Player caster, ICard spell, IAlternativeCost? alternative, ICard? source) =>
        CostReduction.Quote(spell, caster, game.AllPlayers, alternative, additional: null, face: null,
            xValue: null, game.ActivePlayer, announced: null, out _, arriving: source);
}
