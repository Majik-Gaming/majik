using Majik.Core.Abilities;
using Majik.Core.Decisions;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;

namespace Majik.Core.Keywords;

/// <summary>CR 701.38a. One player's vote for one choice.</summary>
internal sealed record Ballot(Player Voter, object Choice);

/// <summary>The ballots of one vote, in the order cast. It keeps who voted for what, not totals.</summary>
internal sealed class VoteTally(IReadOnlyList<object> options, IReadOnlyList<Ballot> ballots)
{
    private readonly object[] _options = [.. options];

    public IReadOnlyList<Ballot> Ballots { get; } = [.. ballots];

    /// <summary>How many votes <paramref name="choice"/> got; it must have been one of the choices.</summary>
    public int CountOf(object choice)
    {
        if (!_options.Contains(choice))
            throw new InvalidOperationException($"'{choice}' was not a choice of this vote.");
        return Ballots.Count(ballot => ballot.Choice.Equals(choice));
    }
}

/// <summary>
/// CR 701.38a-d, 101.4b. The vote: each player, starting with the one the instruction names and going in turn order, chooses one of the
/// choices, knowing the votes already cast. The only code that asks for a vote.
/// </summary>
internal static class VoteAction
{
    public static async Task<VoteTally> RunAsync(
        ResolutionContext rc, Player startingWith, IReadOnlyList<object> options, string prompt)
    {
        ArgumentNullException.ThrowIfNull(rc);
        ArgumentNullException.ThrowIfNull(startingWith);
        var ballots = new List<Ballot>();
        if (rc.Game is not { } game) return new VoteTally(options, ballots);

        // CR 701.38a — turn order from the named player, not the active one.
        foreach (var voter in ApnapOrdering.Players(game.AllPlayers, startingWith))
        {
            // CR 800.4a — a player who has left does not vote; a ballot already cast stays (CR 800.4i).
            if (voter.HasLost) continue;
            var question = Question(rc, voter, options, prompt, ballots);
            if (voter.Game is { Players.Count: > 2 })
            {
                question = question with
                {
                    RebuildAfterDeparture = _ => Question(rc, voter, options, prompt, ballots),
                };
            }

            var answer = await rc.Decisions.Ask(question, rc.Ct).ConfigureAwait(false);
            // A voter who left while being asked has no answer.
            if (answer is { Count: > 0 } && !voter.HasLost) ballots.Add(new Ballot(voter, answer[0]));
        }

        return new VoteTally(options, ballots);
    }

    private static DeclarativeChoice Question(
        ResolutionContext rc, Player voter, IReadOnlyList<object> options, string prompt, IReadOnlyList<Ballot> cast)
    {
        var soFar = cast.Count == 0
            ? "No votes yet."
            : $"Votes so far: {string.Join(", ", cast.Select(ballot => $"{ballot.Voter.Name} voted {ballot.Choice}"))}.";
        var request = new ChoiceRequest(ChoiceKind.PickOne, $"{prompt} {soFar}", Min: 1, Max: 1, options)
        {
            Chooser = voter,
            Vote = new VoteHint(rc.Controller),
        };
        var choice = DeclarativeChoice.Of(voter, rc.Game!.AsSeenBy(voter), request);
        return choice with { Context = rc.ForObject(choice.Context, ChoiceOrigin.EachPlayer) };
    }
}
