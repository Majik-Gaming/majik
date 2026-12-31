using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Costs;
using Majik.Core.StateMachine;
using Majik.Core.Zones;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 702.76a, 702.173a. A possible discount can wait until this turn's combat is over.</summary>
internal sealed class HoldForCombatPrice() : CastHold(97, 97)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        var (game, you, card) = (cast.Game, cast.Self, cast.Card);
        if (cast.Alternative is not null || card is not Card { Zone: ZoneType.Hand } printed
            || game.ActivePlayer != you || game.CurrentPhase != StepStateType.PreCombatMain
            || TurnCastPrice.On(card) is not { Keyword: AlternativePriceKeyword.Freerunning or AlternativePriceKeyword.Prowl } spec
            || spec.Mana.CheapestTotal >= printed.ManaCostValue.CheapestTotal
            || TurnCastPrice.For(card, game.AllPlayers, game.TurnState)?.CanCastFor(card, you) == true) return false;

        var validator = new CombatValidator();
        foreach (var permanent in you.Zones.Battlefield.CardsView.OfType<Permanent>())
        {
            if (!validator.CanAttack(permanent, you) || CombatDamageAssignment.EstimateUnblockedDamage(permanent) <= 0) continue;
            if (CombatPriceSource.Of(permanent, Effects.DamageSourceInfo.Of(permanent)) is not { } source) continue;
            if (spec.Keyword == AlternativePriceKeyword.Freerunning ? source.Assassin || source.Commander : source.SharesCreatureType(card))
                return true;
        }
        return false;
    }
}
