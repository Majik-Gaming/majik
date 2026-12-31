using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;

namespace Majik.Core.Players.Agents.BotPolicies;

internal sealed class DetainTargets() : TargetChoice(84, 64, 64, 64)
{
    internal override IReadOnlyList<object>? Pick(GameContext game, Player self, TargetRequest request,
        ref object? aim, IEnumerable<object>? ranked)
    {
        var (effect, slot) = TargetEffect.PlayerInstruction(game, request);
        if (effect is EffectDef.Instructions steps)
            effect = steps.Steps.OfType<EffectDef.KeywordAction>().FirstOrDefault(action =>
                action.Action is KeywordActionKind.Detain && action.Subject is Affected.Target target && target.Slot == slot);
        if (effect is not EffectDef.KeywordAction { Action: KeywordActionKind.Detain, Subject: Affected.Target targetSlot }
            || targetSlot.Slot != slot) return null;

        return request.LegalCandidates.OfType<Permanent>()
            .Select(permanent => (Permanent: permanent, Value: PermanentBanWorth.Detain(self, permanent)))
            .OrderByDescending(row => row.Value)
            .Where((row, index) => row.Value > 0 || index < request.MinTargets)
            .Take(request.MaxTargets).Select(row => (object)row.Permanent).ToArray();
    }
}
