using Majik.Core.Abilities;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>CR 305.2, 602.2b, 611.2a. Spend a Treasure on a blind play only with time and resources to use the result.</summary>
public static class TreasureExileActivationPolicy
{
    private static readonly ManaCost TwoMana = ManaCost.Parse("{2}");

    internal static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame }
            && TreasureExileActivationFamily.Matches(frame);

    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (!Judges(ability)) return null;

        var self = game.Self;
        if (!game.IsOwnMainPhase(self) || !game.Stack.IsEmpty || self.Zones.Library.Count == 0
            || CreatureSacrificeActivationPolicy.Fodder(ability, self) is not { } fodder
            || SacrificeSituation.OpensALethalAttack(self, game.AllPlayers, [fodder])) return false;

        var dry = new OfferDryRun(game, self.Game?.Services.Effects);
        var mana = new ManaAvailability(PaymentContext.For(self), BotManaPolicy.MayTapOrSpend);
        IReadOnlyCollection<Cards.ICard> paid = [fodder];
        foreach (var way in CastOptions.Candidates(self, game))
        {
            if (way.Kind == CastOptions.SuspendKind
                || dry.Inspect(way) is not { Total: { } total }
                || !CastJudge.WorthMaking(game, way.Card, way.Alternative, free: false)) continue;

            if (mana.CanPayWithAnySource(total.Match, total.Spend.Taking(paid), way.Card, excludedSource: fodder) != ManaAffordability.Payable)
                return false;
        }

        // The top card is unknown. An available land play or two mana remaining gives a reasonable chance to use it.
        return game.LandPlayAvailable && !ExilePlayPermission.PlayableLandsFromExile(self, game.AllPlayers).Any()
            || mana.CanPayWithAnySource(TwoMana, ManaSpendContext.None.Taking(paid), excludedSource: fodder) == ManaAffordability.Payable;
    }
}
