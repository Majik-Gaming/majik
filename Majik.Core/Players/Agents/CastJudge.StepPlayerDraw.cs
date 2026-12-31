using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Rules;
using Majik.Core.StateMachine;

namespace Majik.Core.Players.Agents;

public static partial class CastJudge
{
    // About what an opponent casts before the bot's next turn.
    private const int CastsAhead = 2;

    /// <summary>Whether a permanent that keeps giving cards to whoever takes a draw step or casts a spell helps the bot at
    /// least as much as the table. An opponent spends those cards against everybody, so with several opponents the bot
    /// weighs its own share against their average, not their sum. The body and the damage that public permanents deal for
    /// each draw count too. It never empties the bot's own library or takes its last life (CR 704.5a–b).</summary>
    internal static bool RecurringDrawHasAim(GameContext game, ICard card, bool free)
    {
        if (card is not Permanent permanent) return true;
        var self = game.Self;
        var (ours, theirs) = (0, 0);
        var atEndStep = false;
        var abilities = card.Abilities;
        for (var i = 0; i < abilities.Count; i++)
        {
            if (abilities[i] is not TriggeredAbility { Definition: { } frame }) continue;
            var endStep = ConditionalEndStepDrawPolicy.Read(frame).Draws;
            atEndStep |= endStep > 0;
            var step = StepDraw(frame) + endStep;
            var (own, opposing) = CastDraw(frame);
            ours += step + CastsAhead * own;
            theirs += step + CastsAhead * opposing;
        }
        if (theirs <= 0) return true;

        ours = ExpectedDraws(self, ours);
        if (ours > 0 && ours >= self.Zones.Library.Count
            && self.Replacements?.SavesFromEmptyLibrary(self) != true) return false;
        var hurt = DrawDamage(game, card, self);
        if (LifePayment.IsLethal(self, (1 + ours) * hurt)) return false;

        var hand = self.Zones.Hand.Count - (card.Zone == Zones.ZoneType.Hand ? 1 : 0);
        var value = DrawsValue(hand, ours) - ours * hurt * PerDamage;
        if (permanent.IsEffectivelyCreature())
            value += (permanent.GetEffectivePower() + permanent.GetEffectiveToughness()) * PerBodyPoint;

        var (opponents, given) = (0, 0.0);
        foreach (var opponent in ContextOpponents.Of(game.AllPlayers, self))
        {
            opponents++;
            var draws = ExpectedDraws(opponent, theirs);
            var endStepDamage = ConditionalEndStepDrawPolicy.ProjectedDamage(self, abilities, opponent, opponent.Zones.Hand.Count);
            if (draws == 0 && endStepDamage == 0) continue;
            var damage = draws == 0 ? 0 : DrawDamage(game, card, opponent);
            // A player it finishes is worth more than the cards the others get.
            if (LifePayment.IsLethal(opponent, (1 + draws) * damage + endStepDamage) || opponent.Zones.Library.Count <= draws
                && opponent.Replacements?.SavesFromEmptyLibrary(opponent) != true) given -= Finished;
            else given += DrawsValue(opponent.Zones.Hand.Count, draws) - (draws * damage + endStepDamage) * PerDamage;
        }
        if (opponents > 0) value -= given / opponents;

        // A flash permanent can give us the first extra card by waiting until the turn before ours ends.
        // One that gives cards in the end step gives the first to us when we play it in our own turn (CR 513.1).
        var first = atEndStep ? game.ActivePlayer == self && game.CurrentPhase != StepStateType.End : NextTurnIsOurs(game);
        if (!free && abilities.Any(static ability => ability is KeywordAbility { Keyword: "Flash" })
            && (game.CurrentPhase != StepStateType.End || !first)) return false;
        return value > Even || value >= -Even && (free || first);
    }

    private const double PerDamage = 1 / 8.0;
    private const double PerBodyPoint = 1 / 16.0;
    private const double Finished = 2;
    private const double Even = 1e-9;

    // Each further card is worth less to the player who gets it.
    private static double DrawsValue(int handSize, int draws)
    {
        var value = 0.0;
        for (var i = 0; i < draws; i++) value += 1.0 / (2 + handSize + i);
        return value;
    }

    private static int ExpectedDraws(Player player, int count)
    {
        for (var i = 0; i < count; i++)
            if (player.Replacements?.Prohibits(new DrawCardIntent(player) { Ahead = i }) == true) return i;
        return count;
    }

    // What the card and the permanents on the battlefield deal to this player for each card drawn.
    private static int DrawDamage(GameContext game, ICard entering, Player drawer)
    {
        var damage = From(entering, game.Self, drawer);
        for (var seat = 0; seat < game.AllPlayers.Count; seat++)
        {
            var battlefield = game.AllPlayers[seat].Zones.Battlefield.CardsView;
            for (var i = 0; i < battlefield.Count; i++)
                if (battlefield[i] is Permanent { Controller: { } controller } source && !ReferenceEquals(source, entering))
                    damage += From(source, controller, drawer);
        }
        return damage;

        static int From(ICard source, Player controller, Player drawer)
        {
            var damage = 0;
            var abilities = source is Permanent { IsPresentOnBattlefield: true } permanent
                ? permanent.EffectiveAbilities : source.Abilities;
            for (var i = 0; i < abilities.Count; i++)
                if (abilities[i] is TriggeredAbility { Definition:
                    {
                        If: null, Optional: false, When: TriggerDef.PlayerDraws { Nth: null, ExceptFirstInDrawStep: false } watch,
                        Effect: EffectDef.DealDamage { Recipient: Affected.TriggeringPlayer, Amount: QuantityDef.Fixed each },
                    } }
                    && Names(watch.Who, controller == drawer)) damage += each.Value;
            return damage;
        }
    }

    private static bool Names(TriggerPlayer who, bool you) => who switch
    {
        TriggerPlayer.You => you,
        TriggerPlayer.AnOpponent => !you,
        TriggerPlayer.APlayer => true,
        _ => false,
    };

    // "Whenever an opponent casts a spell, that player draws seven cards": what one cast gives its caster.
    private static (int Own, int Opposing) CastDraw(TriggeredAbilityDef frame)
    {
        if (frame is not { When: TriggerDef.SpellCast { Nth: null, ManaValue: null } watch, If: null } || NamedDraw(frame) is var cards && cards == 0)
            return default;
        return (Names(watch.Who, you: true) ? cards : 0, Names(watch.Who, you: false) ? cards : 0);
    }

    internal static bool NextTurnIsOurs(GameContext game)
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
            When: TriggerDef.EachPlayerStep { Step: StepStateType.Draw }, If: null or ConditionDef.SourceTapState { Tapped: false },
        } ? NamedDraw(frame) : 0;

    private static int NamedDraw(TriggeredAbilityDef frame) =>
        frame is { Optional: false, Effect: EffectDef.PlayersDraw { Who: Drawers.TriggeringPlayer, Count: QuantityDef.Fixed count } }
            ? Math.Max(0, count.Value) : 0;

    // CR 502.2, 504.1. Tap an optional payer that gives opponents more draws before we untap it.
    internal static int RecurringDrawTapCost(GameContext game, Permanent source)
    {
        foreach (var ability in source.EffectiveAbilities)
            if (ability is TriggeredAbility { Definition: { If: ConditionDef.SourceTapState { Tapped: false } } frame }
                && StepDraw(frame) > 0)
            {
                if (game.ActivePlayer == game.Self && game.CurrentPhase is StepStateType.Upkeep or StepStateType.Draw) return 1;
                return game.CurrentPhase == StepStateType.End && NextTurnIsOurs(game) ? 0 : -1;
            }
        return 0;
    }
}
