using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DamageShieldTargets() : TargetChoice(79, 67, 67)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is EffectDef.PreventDividedDamage divided && divided.TargetSlot == slot)
            return PreventionDivision.Targets(game, request.LegalCandidates, divided.Division.TotalFor(self));
        // The shield may be one step of several ("Prevent ... Draw a card").
        var together = effect is EffectDef.Instructions pair && SequenceWorth.UntapShield(pair) is not null ? pair : null;
        if (effect is EffectDef.Instructions joined)
            effect = together is not null && slot == 0 ? SequenceWorth.UntapShield(together)
                : joined.Steps.FirstOrDefault(step =>
                    step is EffectDef.PreventDamage or EffectDef.PreventAllDamageThisTurn && step.JoinedTargetSlot == slot);
        if (effect is EffectDef.PreventAllDamageThisTurn turn && (turn.JoinedTargetSlot == slot || together is not null) && request.MaxTargets > 0)
            return TurnTargets(game, request, turn, together);
        if (effect is not EffectDef.PreventDamage shield || request.MaxTargets != 1) return null;

        object? best = null;
        var score = 0;
        var x = request is ShieldTargetRequest sized ? sized.X : (int?)null;
        foreach (var candidate in request.LegalCandidates)
        {
            var value = DamageShieldWorth.ForTarget(game, shield, candidate, x);
            if (value <= score) continue;
            best = candidate;
            score = value;
        }
        return best is not null ? [best] : null;
    }

    private static IReadOnlyList<object>? TurnTargets(GameContext game, TargetRequest request, EffectDef.PreventAllDamageThisTurn shield,
        EffectDef.Instructions? together)
    {
        var ranked = request.LegalCandidates.Select(candidate => (Candidate: candidate,
                Score: together?.InstructionTargetValue(game, candidate) ?? shield.InstructionTargetValue(game, candidate) ?? 0))
            .OrderByDescending(pick => pick.Score).Take(request.MaxTargets).ToArray();
        if (ranked is not [{ Score: > 0 }, ..])
        {
            if (request.MinTargets == 0) return [];
            // A trigger has to name something: the bot's own creature to shield, an opposing one to hold off.
            if (shield.Damage is { EitherEnd: true } or { From.Kind: DamageEndpointKind.FilteredExceptTarget }) return null;
            var shields = shield.Damage.To.Kind == DamageEndpointKind.Target;
            var idle = request.LegalCandidates.OfType<Permanent>().Where(permanent => permanent.Controller == game.Self == shields)
                .OrderByDescending(SacrificeTradePolicy.GiveUpValue).Take(request.MinTargets).ToArray<object>();
            return idle.Length == request.MinTargets ? idle : null;
        }
        var count = Math.Max(request.MinTargets, ranked.Count(pick => pick.Score > 0));
        return ranked.Take(count).Select(pick => pick.Candidate).ToArray();
    }
}

// CR 601.2b-c: the announced amount travels with the shield's target prompt.
internal sealed record ShieldTargetRequest : TargetRequest
{
    internal ShieldTargetRequest(TargetRequest request, int x) : base(request) => X = x;

    internal int X { get; }
}
