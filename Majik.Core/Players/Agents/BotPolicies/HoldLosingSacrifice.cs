using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Waits with "sacrifices ... of their choice" until the players named give up enough for the card: each gives
/// what they can best spare, so one token of an opponent's stops an edict and one good creature alone invites it
/// (CR 701.21a). A permanent that asks every player as it enters is weighed by what the bot's own side gives, the
/// entrant among it (CR 603.6a).</summary>
internal sealed class HoldLosingSacrifice() : CastHold(101, 101)
{
    // Less than a two-drop costs to give up is never worth a card.
    private const int LeastWorthTaking = 4;

    internal override bool Holds(ref CastHoldQuestion cast)
    {
        // The printed card first, and no lambda here: a card without such words costs the question nothing.
        if ((cast.Card as Card)?.Definition is not { } printed) return false;
        var face = printed.Faces[0];
        if (face.Spell?.Effect is EffectDef.PlayerSacrifices
            { Who: Drawers.Each or Drawers.EachOtherPlayer or Drawers.Target } edict)
            return TakesTooLittle(edict, cast.Game, cast.Self, cast.Card);

        var abilities = face.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbilityDef
                {
                    Optional: false, If: null, When: TriggerDef.EntersSelf,
                    Effect: EffectDef.PlayerSacrifices { Who: Drawers.Each { Group: DamagedPlayers.Each } } entering,
                }) continue;
            return GivesMoreThanItTakes(entering, cast.Game, cast.Self, cast.Card);
        }

        return false;
    }

    private static bool TakesTooLittle(EffectDef.PlayerSacrifices edict, GameContext game, Player self, ICard card)
    {
        var taken = edict.Who is Drawers.Target
            ? game.Opponents.Select(opponent => SacrificeWorth.Of(edict, self, [opponent])).DefaultIfEmpty(0).Max()
            : SacrificeWorth.Of(edict, self, SacrificeWorth.Named(edict, game, self));
        return taken < Math.Max(SacrificeTradePolicy.CardValue(card), LeastWorthTaking);
    }

    private static bool GivesMoreThanItTakes(EffectDef.PlayerSacrifices entering, GameContext game, Player self, ICard card)
    {
        var theirs = game.Opponents.Sum(opponent => SacrificeWorth.Loss(entering, opponent));
        var own = SacrificeWorth.Loss(entering, self);
        if (CurrentCharacteristics.HasType(card, CardType.Creature))
        {
            // With nothing else to give, the entrant is what goes.
            var body = SacrificeTradePolicy.CardValue(card) + 2;
            own = own == 0 ? body : Math.Min(own, body);
        }
        return theirs < own;
    }
}
