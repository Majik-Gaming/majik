using Majik.Core.Cards;

namespace Majik.Core.Players.Agents;

/// <summary>
/// CR 702.51a / 702.66a / 702.126a — how a bot answers "what pays part of this
/// spell's total cost" (<see cref="Majik.Core.Costs.TotalCostPayments"/>):
/// everything that costs it nothing (every offered graveyard card for delve, a
/// permanent with nothing else to do for improvise and convoke), and beyond
/// that only what its mana cannot pay. The prompt names that set
/// (<see cref="Majik.Core.Costs.TotalCostPaymentHint.Recommended"/>), in the
/// order to give them up, and it is always a legal answer: the list of
/// candidates can be longer than the most that may be chosen. Shared by both
/// bot agents.
/// </summary>
public static class TotalCostPaymentPolicy
{
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        answer = Array.Empty<object>();
        if ((request.HarmonizeAnswer ?? request.AssistAnswer) is { } suggested)
        {
            answer = suggested;
            return true;
        }
        if (request.PaysPartOfTotal is not { } hint || !request.Intent.HasAny(BotIntent.TotalCostPayment)) return false;

        answer = hint.Recommended.Take(Math.Max(0, request.Max)).Cast<object>().ToList();
        return true;
    }
}
