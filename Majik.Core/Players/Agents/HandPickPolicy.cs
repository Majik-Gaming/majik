using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents;

/// <summary>
/// The bots' policy for picking a card of its own hand to cast without paying (<see cref="BotIntent.CardAdvantage"/>), or a
/// land or an Equipment to put onto the battlefield (<see cref="BotIntent.Ramp"/>, <see cref="BotIntent.Buff"/>). The most
/// valuable card (<see cref="SacrificeTradePolicy.Value"/>) among those worth it, the first of equals (lands are equal); none
/// when none is and the pick may be declined. What is worth casting is <see cref="CastJudge.WouldCast"/>, to which a bot may add its
/// own judging; what is worth putting in is <see cref="HandEntryPolicy"/>'s rule. A card put in or imprinted
/// (<see cref="BotIntent.CheatIntoPlay"/>) is <see cref="HandEntryPolicy"/>'s. It reads only the chooser's own hand and what
/// every player sees.
/// </summary>
public static class HandPickPolicy
{
    private const BotIntent CastFree = BotIntent.CardAdvantage;
    private const BotIntent PutIn = BotIntent.Ramp | BotIntent.Buff;

    /// <summary>Whether a pick of one card of a hand is for using it.</summary>
    public static bool Judges(BotIntent intent) => intent.HasAny(CastFree | PutIn);

    /// <summary>The card to use, or null to use none.</summary>
    /// <param name="wouldCast">For a free cast: whether the bot would cast the card at this moment.</param>
    public static ICard? Pick(
        Player chooser, IReadOnlyList<ICard> candidates, bool optional, BotIntent intent,
        Func<GameContext, ICard, bool> wouldCast)
    {
        ArgumentNullException.ThrowIfNull(chooser);
        ArgumentNullException.ThrowIfNull(candidates);
        ArgumentNullException.ThrowIfNull(wouldCast);

        var casting = intent.HasAny(CastFree) ? Now(chooser) : null;
        ICard? best = null, any = null;
        foreach (var card in candidates)
        {
            var value = SacrificeTradePolicy.Value(card);
            if (any is null || value > SacrificeTradePolicy.Value(any)) any = card;
            if (best is not null && value <= SacrificeTradePolicy.Value(best)) continue;
            if (intent.HasAny(CastFree) ? casting is not null && !wouldCast(casting, card)
                    : !HandEntryPolicy.Worth(card)) continue;
            best = card;
        }
        // CR 608.2d, 609.3: one that must be chosen is chosen however poor.
        return best ?? (optional ? null : any);
    }

    /// <summary>The board as <paramref name="self"/> sees it while something resolves, with the game's spell definitions;
    /// null for a player in no game.</summary>
    private static GameContext? Now(Player self)
    {
        if (self.Game is not { } game) return null;
        var resolve = SpellDefinitionResolverFactory.Create(game.Services.Cards, game.Services);
        return new GameContext(self, game.Players, self, turnNumber: 0, currentPhase: null, game.Services.Stack)
        {
            SpellDefinitions = resolve is null ? null : (card, caster) => resolve(card, caster, game.Services.Stack),
        };
    }
}
