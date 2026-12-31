using Majik.Core.Cards;
using Majik.Core.CardText.Families;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class PermanentBanTargets() : TargetChoice(82, 59, 62, 62)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is EffectDef.Instructions steps && !TurnProhibitionActivationFamily.IsTapBan(steps))
            effect = steps.Steps.FirstOrDefault(step => IsBanAt(step, slot));
        if (effect is null || !IsBanAt(effect, slot)) return null;

        return request.LegalCandidates.OfType<Permanent>()
            .Select(permanent => (Permanent: permanent, Value: effect.InstructionTargetValue(game, permanent) ?? 0))
            .OrderByDescending(row => row.Value)
            .Where((row, index) => row.Value > 0 || index < request.MinTargets)
            .Take(request.MaxTargets).Select(row => (object)row.Permanent).ToArray();
    }

    private static bool IsBanAt(EffectDef effect, int slot) =>
        effect is EffectDef.KeywordAction { Action: KeywordActionKind.Detain, Subject: Affected.Target target }
            && target.Slot == slot
        || slot == 0 && TurnProhibitionActivationFamily.IsTapBan(effect);
}
