using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Names the creatures of the forced block the bot wants (CR 509.1c): the blocker its attacker beats, and the
/// attacker that beats it. With no such fight an optional target is left out, and a required blocker is one whose block
/// costs the bot least.</summary>
internal sealed class DeclarationRequirementTargets() : TargetChoice(81, 58, 58)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        if (request.CopyRetarget is not null || request.MaxTargets != 1) return null;
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (DeclarationRequirementPolicy.Read(effect) is not { } forced
            || slot != forced.BlockerSlot && slot != forced.AttackerSlot
            || (request.DamageForecastSource ?? game.Stack.LatestCastBy(self)?.Card) is not { } source) return null;

        var named = request.LegalCandidates.OfType<Permanent>();
        var attackers = slot == forced.AttackerSlot ? named
            : forced.AttackerSlot is { } other ? OfSlot(other, self.Zones.Battlefield.CardsView)
            : DeclarationRequirementPolicy.OfSource(forced.Attacker, source);
        var fights = ForcedBlockForecast.For(game);
        var fight = fights is null ? default
            : forced.Duty.Action == DeclarationAction.BeBlocked
                ? fights.BestLure(attackers, forced.Duty.Eligible, source as Permanent, forced.Change)
                : fights.BestBlock(attackers, slot == forced.BlockerSlot ? named
                    : OfSlot(forced.BlockerSlot!.Value, game.AllPlayers.SelectMany(seat => seat.Zones.Battlefield.CardsView)), forced.Change);
        if ((slot == forced.BlockerSlot ? fight.Blocker : fight.Attacker) is { } pick) return [pick];
        if (slot != forced.BlockerSlot) return null;
        if (request.MinTargets == 0) return [];
        return [named.MinBy(creature => (creature.Controller == self ? 0 : 1, creature.IsTapped ? 0 : 1, creature.CombatDamagePower()))!];

        // CR 601.2c: an earlier slot is settled, a later one still open.
        IEnumerable<Permanent> OfSlot(int at, IEnumerable<object> open) =>
            (at < slot && request.EarlierPicks.Count > 0 ? request.EarlierPicks : open).OfType<Permanent>();
    }
}
