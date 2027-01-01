using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>CR 603.3, 603.4. Prefer an otherwise equal cast that does not give an opponent a creature.
/// This is a tie-breaker, never a veto of the only play.</summary>
internal sealed class AwakeningCastValue() : FutureCastValue(40, 40)
{
    internal override double Score(GameContext game, ICard card, bool client)
    {
        var players = game.AllPlayers;
        for (var p = 0; p < players.Count; p++)
        {
            var player = players[p];
            if (!ContextOpponents.AreOpposed(game.Self, player)) continue;
            var field = player.Zones.Battlefield.CardsView;
            for (var i = 0; i < field.Count; i++)
                if (field[i] is Permanent { IsPresentOnBattlefield: true } permanent && Wakes(permanent, card))
                    return client ? -0.25 : -1;
        }
        return 0;
    }

    internal static bool Wakes(Permanent sleeper, ICard spell)
    {
        var abilities = sleeper.Abilities;
        for (var i = 0; i < abilities.Count; i++)
            if (abilities[i] is TriggeredAbility { Definition:
                {
                    When: TriggerDef.SpellCast
                    {
                        Who: TriggerPlayer.AnOpponent or TriggerPlayer.APlayer, Spell: var kind, Nth: null, ManaValue: null,
                    },
                    Effect: EffectDef.BecomeForm { Type: CardType.Creature },
                } } trigger && trigger.IsActiveFace() && !trigger.SourceAlreadyFailsItsIf
                && (kind is null || Triggers.CastMatches(spell, kind))) return true;
        return false;
    }
}
