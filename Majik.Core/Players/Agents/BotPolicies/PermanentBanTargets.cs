using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class PermanentBanTargets() : TargetChoice(82, 59, 62, 62)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        var ban = effect is EffectDef.Instructions joined ? joined.Steps.FirstOrDefault(step => IsBanAt(step, slot)) : effect;
        if (ban is null || !IsBanAt(ban, slot)) return null;
        // A joined ban is worth what its other steps make of it; a keyword action beside other steps is judged alone.
        if (ban is not EffectDef.PermanentBan) effect = ban;

        return request.LegalCandidates.OfType<Permanent>()
            .Select(permanent => (Permanent: permanent, Value: effect!.InstructionTargetValue(game, permanent) ?? 0))
            .OrderByDescending(row => row.Value)
            .Where((row, index) => row.Value > 0 || index < request.MinTargets)
            .Take(request.MaxTargets).Select(row => (object)row.Permanent).ToArray();
    }

    private static bool IsBanAt(EffectDef effect, int slot) =>
        effect is EffectDef.KeywordAction { Action: KeywordActionKind.Detain or KeywordActionKind.Suspect, Subject: Affected.Target target }
            && target.Slot == slot
        || effect is EffectDef.PermanentBan { Who: Affected.Target banned } && banned.Slot == slot;
}
