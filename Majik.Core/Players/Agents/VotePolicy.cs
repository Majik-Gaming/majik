namespace Majik.Core.Players.Agents;

/// <summary>
/// CR 701.38a. The one bot policy for a ballot, shared by both bot agents: the controller of the vote takes the first option the card
/// prints, every other player the last, so an opponent does not vote for the caster's outcome. It reads no hidden zone.
/// </summary>
public static class VotePolicy
{
    /// <summary>Answer a ballot (<see cref="ChoiceRequest.Vote"/> with a <see cref="ChoiceRequest.Chooser"/>).
    /// Returns false for any other request.</summary>
    public static bool TryChoose(ChoiceRequest request, out IReadOnlyList<object> answer)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Vote is not { } vote || request.Chooser is not { } voter || request.Candidates is not { Count: > 0 } options)
        {
            answer = Array.Empty<object>();
            return false;
        }

        answer = [ReferenceEquals(voter, vote.Controller) ? options[0] : options[^1]];
        return true;
    }
}
