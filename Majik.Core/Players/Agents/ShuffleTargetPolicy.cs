using Majik.Core.CardData;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.Core.Targeting;

namespace Majik.Core.Players.Agents;

/// <summary>Whose cards a bot shuffles into a library (CR 701.24). A shuffle alone gains nothing unless it takes a card an
/// opponent can still use from the graveyard, or refills the bot's own short library. Public zones only.</summary>
public static class ShuffleTargetPolicy
{
    // About as many cards as a wheel and the next draw steps take.
    private const int ShortLibrary = 10;

    /// <summary>What the shuffle gains <paramref name="self"/> when <paramref name="player"/> does it.</summary>
    private static int Gain(Player self, Player player, EffectDef.ShuffleRedraw shuffle) =>
        // The redraw is a gift to whoever makes it.
        shuffle.Count != 0 ? (ContextOpponents.AreOpposed(self, player) ? -1 : 1) : RefillGain(self, player, shuffle.From);

    internal static int RefillGain(Player self, Player player, ShuffleSources from)
    {
        var opposed = ContextOpponents.AreOpposed(self, player);
        var lost = from == ShuffleSources.Graveyard ? 0 : player.Zones.Hand.Count;
        var refill = lost;
        if (from != ShuffleSources.Hand)
        {
            var yard = player.Zones.Graveyard.CardsView;
            refill += yard.Count;
            foreach (var card in yard)
                if (GraveyardHateActivationPolicy.UsableFromGraveyard(card)) lost++;
        }

        // CR 104.3c: a player with few cards left to draw is better off with more of them.
        var gained = player.Zones.Library.Count < ShortLibrary ? refill : 0;
        return opposed ? lost - gained : gained - lost;
    }

    internal static bool WorthCasting(GameContext game, EffectDef.ShuffleRedraw shuffle)
    {
        var self = game.Self;
        var players = game.AllPlayers.Where(static player => player.IsInGame);
        return shuffle.Who switch
        {
            null => Gain(self, self, shuffle) > 0,
            Drawers.Target => players.Any(player => Gain(self, player, shuffle) > 0),
            Drawers.Each { Group: DamagedPlayers.Opponents } => players
                .Where(player => ContextOpponents.AreOpposed(self, player)).Sum(player => Gain(self, player, shuffle)) > 0,
            _ => players.Sum(player => Gain(self, player, shuffle)) > 0,
        };
    }

    /// <summary>The player for the target of a shuffle; null for any other request.</summary>
    public static IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request)
    {
        ArgumentNullException.ThrowIfNull(game);
        ArgumentNullException.ThrowIfNull(self);
        ArgumentNullException.ThrowIfNull(request);
        if (request.CopyRetarget is not null) return null;
        // A request of a cast may leave its instruction and its candidates to the spell being cast (CR 601.2c).
        var casting = game.Stack.BeingCast.LastOrDefault(cast => ReferenceEquals(cast.Caster, self));
        var (effect, slot) = TargetEffect.InstructionOf(
            request.Effect ?? (casting is null ? null : game.SpellDefinitions?.Invoke(casting.Card, self)?.Effect),
            request, request.RequirementIndex);
        if (effect?.ShuffleOfTarget(slot) is not { } shuffle) return null;
        IEnumerable<object> candidates = request.LegalCandidates;
        if (request.LegalCandidates.Count == 0 || request.CandidatesSynthesized)
        {
            if (casting is null) return null;
            candidates = TargetEvaluator.Candidates(request.Spec, game, new TargetChooser(self, casting.Card, SourceIsSpell: true));
        }

        Player? best = null;
        var most = 0;
        foreach (var candidate in candidates)
        {
            if (candidate is not Player { IsInGame: true } player) continue;
            var gain = Gain(self, player, shuffle);
            // Of equals the bot itself: it gives no opponent cards back.
            if (best is not null && (gain < most || gain == most && !ReferenceEquals(player, self))) continue;
            (best, most) = (player, gain);
        }

        return best is null ? null : [best];
    }
}
