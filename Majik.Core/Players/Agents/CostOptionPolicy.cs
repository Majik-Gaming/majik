using Majik.Core.Cards;
using Majik.Core.Costs;

namespace Majik.Core.Players.Agents;

/// <summary>
/// CR 601.2b — how a bot answers "which option of this 'or' cost do you pay?"
/// (<see cref="BotIntent.CostOption"/>, <see cref="IChooseCostOption"/>). It
/// compares the resources spent by each branch of a printed cast payment.
/// </summary>
public static class CostOptionPolicy
{
    /// <summary>Answer a cost-option request; false for any other request.</summary>
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        var options = (request.Candidates ?? Array.Empty<object>()).OfType<CostOption>().ToList();
        if (!request.Intent.HasAny(BotIntent.CostOption) || options.Count == 0)
        {
            answer = Array.Empty<object>();
            return false;
        }
        var chosen = request.CastPrice is { } price
            ? BotPolicies.PriceBranchValue.Choose(price, options)
            : options.FirstOrDefault(o => !o.IsMana) ?? options[0];
        answer = [chosen];
        return true;
    }
}
