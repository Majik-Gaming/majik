using Majik.Core.Cards;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Players.Agents.BotPolicies;

namespace Majik.Bot.Heuristic;

/// <summary>
/// #5179 — the bot's one answer to a yes or no, from what the question carries:
/// its words, its intent, the card it names and the game it is shown. Every
/// prompt method of <see cref="BotPlayerAgent"/> and of the search's
/// <see cref="Search.SearchAgent"/> that asks yes or no ends here, so the
/// answer does not depend on which method the engine called. A cost offered
/// with its <see cref="PaymentOffer"/> is weighed by
/// <see cref="PaymentOfferPolicy"/> instead.
/// </summary>
internal static class YesNoPolicy
{
    /// <summary>Whether <paramref name="self"/> says yes: never to a life
    /// payment that loses the game, and otherwise by <paramref name="intent"/>.</summary>
    public static bool Accepts(
        Player self, GameContext? view, string question, BotIntent intent, string? sourceName) =>
        view?.HandRedrawCount is { } count
            ? count <= Search.DrawRule.Spare(view, self) && DiscardForDrawPolicy.ShouldRedraw(self, count) :
        // CR 508.1j, 509.1f. TollJudge already chose what to pay when the bot declared.
        view is { IsDeclarationPayment: true } ||
        // CR 119.4 / 704.5a — a "pay N life" offer that would take the bot to
        // 0 or less loses the game.
        !BotLifePolicy.RefusesOffer(self, question)
        && !Search.DrawRule.DeclinesOffer(view, self, question)
        && !Majik.Core.Players.Agents.LifeLossRule.DeclinesOffer(view, self, question)
        && BaselineAnswers.YesByIntent(intent);

    /// <summary>The same answer to a yes or no asked as a <see cref="ChoiceRequest"/>.
    /// A reflexive trade is weighed by <see cref="SacrificeTradePolicy"/>, which
    /// reads what is given up and what the trigger could target.</summary>
    public static IReadOnlyList<object> Answer(Player self, GameContext? view, ChoiceRequest request)
    {
        var yes = request switch
        {
            { Trade: { } trade } => SacrificeTradePolicy.AcceptsTrade(view, trade),
            { Intent: BotIntent.LibraryReorder } =>
                TopSelection.ShouldShuffle(self, request.Candidates.FirstOrDefault() as ICard),
            _ => Accepts(self, view, request.Description, request.Intent, sourceName: null),
        };
        if (!yes) return Array.Empty<object>();
        return request.Candidates is { Count: > 0 } candidates ? new[] { candidates[0] } : new object[] { true };
    }

}
