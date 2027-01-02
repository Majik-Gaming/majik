using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Players;

namespace Majik.Core.Primitives;

public static partial class DiscardChoice
{
    // CR 608.2d, 609.3: a hand of one eligible card goes whole either way, so there is nothing to offer.
    private static async Task<Dictionary<Player, ICard>?> OfferAlternative(ResolutionContext rc,
        IReadOnlyList<Player> players, Dictionary<Player, FrozenHand> hands, DiscardRule rule, IDecisions? through)
    {
        if (rule.InsteadKind is not { } kind || rule.Count <= 1) return null;
        var offered = await EachPlayer.ChooseAsync<ICard?>(rc, players, (player, _) =>
        {
            var eligible = hands[player].Eligible();
            if (eligible.Count <= 1) return null;
            var options = eligible.Where(kind).ToList();
            return Decision(rc, player, rule.InsteadPrompt ?? "Choose a card to discard instead, or decline",
                options, optional: true, suggested: options.FirstOrDefault());
        }, through).ConfigureAwait(false);
        var accepted = new Dictionary<Player, ICard>(ReferenceEqualityComparer.Instance);
        foreach (var (player, pick) in offered)
            if (pick is not null) accepted[player] = pick;
        return accepted;
    }
}
