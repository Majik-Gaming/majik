using Majik.Core.CardData;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Which player's creatures are dealt the damage, shrink or phase out: the opponent who loses most by it, never the bot itself while
/// another is legal (CR 115.1, 608.2h). It is measured as the cast is (<see cref="SweepForecast.OfNamed"/>), with the
/// direct hit on the same target; equal losses go to the opponent who threatens most. A change of the turn names whoever
/// gains the bot most, which may be the bot (<see cref="TurnChangePolicy.NamedGroupWorth"/>).</summary>
internal sealed class TargetedPlayersCreatures() : TargetChoice(68, strategy: 78)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.CopyRetarget is not null) return null;
        // A spell's request carries no effect unless its announcement changed it: the cast is read instead.
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        var changes = TurnChangePolicy.NamedGroup(effect)?.Slot == slot;
        if (!changes && !SweepForecast.NamesTheGroup(effect, slot)
            || (request.DamageForecastSource ?? game.Stack.LatestCastBy(self)?.Card) is not { } source) return null;
        object? best = null;
        var score = (Gain: 0, Opposed: false, Loss: 0, Threat: 0d);
        foreach (var candidate in request.LegalCandidates)
        {
            if (SweepForecast.ControllerOf(candidate) is not { } player) continue;
            var opposed = ContextOpponents.AreOpposed(self, player);
            var found = (changes ? TurnChangePolicy.NamedGroupWorth(effect, candidate, game) : 0, opposed,
                changes ? 0 : SweepForecast.OfNamed(effect!, slot, game, source, candidate),
                opposed ? OpponentThreat.Score(self, player) : 0d);
            if (best is null || found.CompareTo(score) > 0) (best, score) = (candidate, found);
        }

        return best is null ? null : !score.Opposed && request.MinTargets == 0 ? [] : [best];
    }
}
