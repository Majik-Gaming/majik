using Majik.Core.Abilities;
using Majik.Core.Decisions;

namespace Majik.Core.Players.Agents.BotPolicies;

/// <summary>Values each offered mode using this firing's source, controller and targets (CR 603.3c–d).</summary>
internal static class TriggerModePolicy
{
    internal sealed record Offer(TriggeredAbility Trigger, IReadOnlyList<int> Indexes) : DecisionContext(DecisionReason.Modes);

    internal static IReadOnlyList<int>? Choose(ChooseOption options, Offer offer) =>
        ModeJudge.ChooseForTrigger(offer.View!, offer.Trigger, offer.Indexes, options.Min, options.Max);
}
