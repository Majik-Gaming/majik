using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Payments;
using Majik.Core.Rules;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 603.3, 701.6a. A cast that will be countered by its controller's own trigger must earn its cost in tokens.</summary>
internal sealed class HoldCounteredForTokens() : CastHold(241, 241)
{
    internal override bool Holds(ref CastHoldQuestion cast)
    {
        var you = cast.Self;

        int? mana = null;
        var points = 0.0;
        var board = you.Zones.Battlefield.CardsView;
        for (var i = 0; i < board.Count; i++)
        {
            if (board[i] is not Permanent { IsPresentOnBattlefield: true } source || source.Controller != you) continue;
            var abilities = source.EffectiveAbilities;
            for (var j = 0; j < abilities.Count; j++)
            {
                if (abilities[j] is not TriggeredAbility trigger || !trigger.IsActiveFace()
                    || trigger.Definition is not { If: null, Optional: false, Effect: EffectDef.Instructions steps,
                        When: TriggerDef.SpellCast { Who: TriggerPlayer.You, IsNoncreature: true, Nth: null } }
                    || !JoinedRow.IsCounterCastThenTokens(steps)) continue;

                if (mana is null)
                {
                    if (CurrentCharacteristics.HasType(cast.Card, CardType.Creature)
                        || cast.Card.Abilities.OfType<KeywordAbility>().Any(KeywordMarkers.IsUncounterable)
                        || CastingRestrictions.CastWouldBeUncounterable(cast.Card, you)
                        || SpellsCannotBeCounteredAbility.Protects(you, cast.Card)) return false;
                    var extra = (cast.Additional ?? []).Concat(cast.Definition?.AdditionalCostsOrEmpty ?? []).Distinct().ToArray();
                    var price = TotalCost.ForCast(cast.Card, you, cast.Game.AllPlayers, cast.Alternative, extra,
                        activePlayer: cast.Game.ActivePlayer);
                    // X is still open here. A higher announced X may earn a worthwhile batch.
                    if (price.Mana.HasX) return false;
                    mana = price.Mana.CheapestTotal;
                }
                points += TokenTriggerValue.CountedPoints((EffectDef.CreateCreatureTokens)steps.Steps[1], you, mana.Value);
                if (points >= CreatureSacrificeActivationPolicy.PointsPerCard) return false;
            }
        }
        return mana is not null;
    }
}
