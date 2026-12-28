using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    internal static bool RecurringDrawHasAim(GameContext game, ICard card, bool free)
    {
        if (card is not Permanent) return true;
        var draws = 0;
        var hurtsSelf = 0;
        var hurtsOpponents = 0;
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility { Definition: { } frame }) continue;
            draws += StepDraw(frame);
            if (frame is not
                {
                    If: null, Optional: false, When: TriggerDef.PlayerDraws { Nth: null } watch,
                    Effect: EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed damage },
                }) continue;
            if (watch.Who is TriggerPlayer.You or TriggerPlayer.APlayer) hurtsSelf += damage.Value;
            if (watch.Who is TriggerPlayer.AnOpponent or TriggerPlayer.APlayer) hurtsOpponents += damage.Value;
        }
        if (draws <= 0) return true;

        var self = game.Self;
        var ours = ExpectedDraws(self, draws);
        if (ours >= self.Zones.Library.Count && self.Replacements?.SavesFromEmptyLibrary(self) != true) return false;
        if (hurtsSelf > 0 && self.LifeTotal <= (1 + ours) * hurtsSelf) return false;

        var hand = self.Zones.Hand.Count - (card.Zone == Zones.ZoneType.Hand ? 1 : 0);
        var value = ours * DrawValue(hand);
        var opponents = 0;
        foreach (var opponent in game.AllPlayers)
        {
            if (opponent == self || opponent.HasLost || !ContextOpponents.AreOpposed(self, opponent)) continue;
            opponents++;
            var theirs = ExpectedDraws(opponent, draws);
            if (theirs > 0 && opponent.Zones.Library.Count <= theirs
                && opponent.Replacements?.SavesFromEmptyLibrary(opponent) != true) return true;
            value -= theirs * DrawValue(opponent.Zones.Hand.Count);
            // Damage to a player near zero can outweigh the cards that player draws.
            if (hurtsOpponents > 0 && opponent.LifeTotal <= (1 + theirs) * hurtsOpponents) return true;
            value += theirs * hurtsOpponents / 8.0;
        }
        value -= ours * hurtsSelf / 8.0;
        // A flash permanent can give us the first extra card by waiting until the turn before ours ends.
        if (!free && card.Abilities.Any(static ability => ability is KeywordAbility { Keyword: "Flash" })
            && (game.CurrentPhase != StepStateType.End || !NextTurnIsOurs(game))) return false;
        return value > 0 || opponents == 1 && value == 0 && (free || NextTurnIsOurs(game));
    }

    private static double DrawValue(int handSize) => 1.0 / (2 + handSize);

    private static int ExpectedDraws(Player player, int count)
    {
        for (var i = 0; i < count; i++)
            if (player.Replacements?.Prohibits(new DrawCardIntent(player) { Ahead = i }) == true) return i;
        return count;
    }

    private static bool NextTurnIsOurs(GameContext game)
    {
        if (game.ActivePlayer is null) return false;
        var seats = Services.ApnapOrdering.Players(game.AllPlayers, game.ActivePlayer);
        for (var i = 1; i < seats.Count; i++)
            if (!seats[i].HasLost) return seats[i] == game.Self;
        return false;
    }

    private static int StepDraw(TriggeredAbilityDef frame) =>
        frame is
        {
            When: TriggerDef.EachPlayerStep { Step: StepStateType.Draw }, Optional: false,
            If: null or ConditionDef.SourceTapState { Tapped: false },
            Effect: EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer, Count: QuantityDef.Fixed count },
        } ? Math.Max(0, count.Value) : 0;

    // CR 502.2, 504.1. Tap an optional payer that gives opponents more draws before we untap it.
    internal static int RecurringDrawTapCost(GameContext game, Permanent source)
    {
        foreach (var ability in source.EffectiveAbilities)
            if (ability is TriggeredAbility { Definition: { If: ConditionDef.SourceTapState { Tapped: false } } frame }
                && StepDraw(frame) > 0)
            {
                if (game.ActivePlayer == game.Self && game.CurrentPhase == StepStateType.Upkeep) return 1;
                return game.CurrentPhase == StepStateType.End && NextTurnIsOurs(game) ? 0 : -1;
            }
        return 0;
    }
}
