using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Tokens;

namespace Majik.Core.Players.Agents;

/// <summary>Values a fixed batch of predefined tokens for both bots from the public board.</summary>
internal static class PredefinedTokensWorth
{
    internal static int Counted(EffectDef.CreatePredefinedTokens batch, Player you, ICard? source,
        Func<Permanent, bool>? givesUp)
    {
        var permanent = source as Permanent;
        if (givesUp is not null && permanent is null) return 0;
        var count = AmountForecast.For(batch.Count, you, source as Card, permanent,
            sacrificesSource: permanent is not null && givesUp?.Invoke(permanent) == true);
        return count is { } amount ? AfterReplacements(batch, you, amount, givesUp) : 0;
    }

    internal static int AfterReplacements(EffectDef.CreatePredefinedTokens batch, Player you, int count,
        Func<Permanent, bool>? givesUp)
    {
        if (count <= 0) return 0;
        var spec = TokenFactory.PredefinedSpec(batch.Token);
        var actual = TokenTriggerValue.Forecast(new TokenCreationIntent(you, spec, count)
            { EntersTapped = batch.Tapped }, leaving: null);
        var total = 0;
        for (var i = 0; i < actual.PartCount; i++)
        {
            var part = actual.PartAt(i);
            total += part.Spec == spec
                ? Of(batch.Token, part.Count, you.Zones.Library.Count, givesUp) : part.Count;
        }
        return total;
    }

    internal static int Of(PredefinedToken token, int count, int library, Func<Permanent, bool>? givesUp)
    {
        if (token == PredefinedToken.Clue)
            return Math.Min(count, library) * (CreatureSacrificeActivationPolicy.PointsPerCard - 2);

        // A future mana source does not by itself justify giving up a permanent.
        if (givesUp is not null && (token == PredefinedToken.Treasure || token == PredefinedToken.Gold))
            return 0;

        return count;
    }

    internal static bool CanTap(ActivatedAbility ability, GameContext game)
    {
        foreach (var cost in ability.Costs)
        {
            if (cost is not ITapChoiceCost tap) continue;
            var eligible = tap.EligibleToTap(game.Self);
            if (game.ActivePlayer == game.Self && game.CombatStillAhead && eligible.Any(card => card.IsEffectivelyCreature()))
                return false;

            // Preserve the blockers that the tap policy keeps for a resolution-time cost, too.
            if (TapCostPolicy.SpareForResolution(game.Self, eligible).Count < tap.Requirement.Count) return false;
        }
        return true;
    }
}
