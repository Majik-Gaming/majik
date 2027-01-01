using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Payments;
using Majik.Core.Players;

namespace Majik.Core.Players.Agents;

/// <summary>Both bots prefer the spell's payment proposal, with a limit for draws and life loss (CR 704.5a–b).</summary>
internal static class CastManaDrawPolicy
{
    internal static PaymentAnswer? Choose(GameContext game, PaymentRequest request)
    {
        if (PaymentPreference.For(request.Cost, request.Context) is not { } wish) return null;
        int? cap = null;
        if (wish.Measure == PaymentMeasure.Colors && request.Source is Card card
            && game.SpellDefinitions?.Invoke(card, request.Context.Payer) is { } definition
            && CastManaDrawForecast.Reads(definition.Effect))
            cap = Cap(game, request.Context.Payer, card, definition);
        // A "converge" sweep takes the colors that trade best, which is not always the most of them.
        if (wish.Measure == PaymentMeasure.Colors && request.Source is Card converged
            && game.SpellDefinitions?.Invoke(converged, request.Context.Payer) is { } sweep
            && SweepForecast.ColorsWanted(sweep, game, converged) is { } colors)
            cap = colors;
        // With no Treasure mana to spend, the bot pays as for any other spell.
        if (wish.Measure == PaymentMeasure.Treasure && (request.Proposal is not { } plan || wish.Count(plan) == 0)) return null;
        return request.PreferredAnswer(wish, cap);
    }

    internal static int Cap(GameContext game, Player caster, ICard source, SpellDefinition definition)
    {
        var draws = DrawsLeft(game, caster);
        var cap = Math.Clamp(draws, 0, 5);
        while (cap > 0 && LifeLossRule.RefusesCast(game, caster, source, CastManaDrawForecast.WithCount(definition, cap), free: false))
            cap--;
        return cap;
    }

    internal static int DrawsLeft(GameContext game, Player caster) =>
        caster.Replacements?.SavesFromEmptyLibrary(caster) == true ? int.MaxValue
            : caster.Zones.Library.Count - PairedDrawPolicy.CommittedTakes(game, caster) - 1;
}
