using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Game.Offering;
using Majik.Core.Keywords;
using Majik.Core.Mana;
using Majik.Core.Payments;
using Majik.Core.Rules;
using Majik.Core.ValueObjects;

namespace Majik.Core.Players.Agents;

/// <summary>CR 305.2, 602.2b, 611.2a. Spend a Treasure on a blind play only with time and resources to use the result.</summary>
public static class TreasureExileActivationPolicy
{
    private static readonly ManaCost TwoMana = ManaCost.Parse("{2}");

    internal static bool HasManaLeftAfterAttack(Player player, Permanent? attacker)
    {
        var mana = new ManaAvailability(PaymentContext.For(player), BotManaPolicy.MayTapOrSpend);
        var spend = attacker is not null && !CombatAbilities.HasVigilance(attacker)
            ? ManaSpendContext.None.Taking([attacker]) : ManaSpendContext.None;
        return mana.CanPayWithAnySource(TwoMana, spend) == ManaAffordability.Payable;
    }

    internal static bool Judges(IActivatedAbility ability) =>
        ability is ActivatedAbility { Definition: ActivatedAbilityDef frame }
            && TreasureExileActivationFamily.Matches(frame);

    public static bool? Worth(IActivatedAbility ability, GameContext game)
    {
        if (!Judges(ability)) return null;

        var self = game.Self;
        return CreatureSacrificeActivationPolicy.Fodder(ability, self) is { } fodder
            && !SacrificeSituation.OpensALethalAttack(self, game.AllPlayers, [fodder])
            && CanUseThisTurn(ability, game);
    }

    /// <summary>Whether a card exiled unseen by <paramref name="ability"/> could still be played this turn after its price is
    /// paid, with nothing the bot would rather cast made too dear.</summary>
    internal static bool CanUseThisTurn(IActivatedAbility ability, GameContext game)
    {
        var self = game.Self;
        if (!game.IsOwnMainPhase(self) || !game.Stack.IsEmpty || self.Zones.Library.Count == 0) return false;
        var price = ActivationLegality.PreviewManaCost(ability, self);
        var paid = CreatureSacrificeActivationPolicy.Fodders(ability, self);
        var fodder = paid.FirstOrDefault();
        var dry = new OfferDryRun(game, self.Game?.Services.Effects);
        var mana = new ManaAvailability(PaymentContext.For(self), BotManaPolicy.MayTapOrSpend);
        foreach (var way in CastOptions.Candidates(self, game))
        {
            if (way.Kind == CastOptions.SuspendKind
                || dry.Inspect(way) is not { Total: { } total }
                || !CastJudge.WorthMaking(game, way.Card, way.Alternative, free: false)) continue;

            if (mana.CanPayWithAnySource(total.Match.Combine(price), total.Spend.Taking(paid), way.Card, excludedSource: fodder) != ManaAffordability.Payable)
                return false;
        }

        // The top card is unknown. An available land play or two mana remaining gives a reasonable chance to use it.
        return game.LandPlayAvailable && !ExilePlayPermission.PlayableLandsFromExile(self, game.AllPlayers).Any()
            || mana.CanPayWithAnySource(TwoMana.Combine(price), ManaSpendContext.None.Taking(paid), excludedSource: fodder) == ManaAffordability.Payable;
    }
}
