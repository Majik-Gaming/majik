using FluentAssertions;
using Majik.Core.CardData;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>
/// #4156 review — a refusal reason a player sees names the
/// item that tracks the gap. That item must be open: a closed item leaves the
/// player pointed at finished work. Runs in the full-game gate step and in the
/// daily gate, which have the token to read item states (as the gate's allow-list
/// lookup, #4215). A closed or unreadable item fails the daily gate and the Project
/// pilot, and warns everywhere else: an item is closed on the board, whatever pull
/// request is running (<see cref="GateAllowListPolicy.ItemStateFails"/>).
/// </summary>
[Trait("Category", "FullGameGate")]
[Trait("NotAGuard", "the hosted full-game gate checks live tracking states")]
public class RefusalReasonsCiteOpenItemsTests
{
    private readonly ITestOutputHelper _output;

    public RefusalReasonsCiteOpenItemsTests(ITestOutputHelper output) => _output = output;

    [Fact]
    public void EveryCitedItem_IsOpen()
    {
        var cited = CardImplementation.CitedItems();
        cited.Should().NotBeEmpty();

        var states = GitHubIssueState.Shared;
        if (states.ProjectPilotActive)
        {
            states.UnreadablePilotAliases().Should().BeEmpty("the three reviewed Project aliases require verified draft states");
            _output.WriteLine("Verified Project draft states for #3606, #3661 and #3902.");
        }
        states.ReadOpenItems();
        var closed = new List<string>();
        var unknown = new List<int>();
        foreach (var (issue, where) in cited)
        {
            var open = states.IsOpen(issue);
            if (open is true) continue;
            if (LegacyGateIssues.CarriedOn.TryGetValue(issue, out var item))
                _output.WriteLine($"#{issue} ({where}) is not open. Its work goes on in Project item {item}.");
            else if (open is false) closed.Add($"#{issue} ({where})");
            else unknown.Add(issue);
        }

        var problems = new List<string>();
        if (closed.Count > 0)
            problems.Add($"Refusal reasons: a closed item is cited, re-point it to the open item for its class: {string.Join(", ", closed)}.");
        if (unknown.Count > 0)
            problems.Add($"Refusal reasons: could not read the state of {string.Join(", ", unknown.Select(n => $"#{n}"))}.");

        if (GateAllowListPolicy.ItemStateFailsThisRun)
            problems.Should().BeEmpty("a refusal reason cites an open item whose state can be read");
        foreach (var warning in problems) _output.WriteLine(warning);
        if (Environment.GetEnvironmentVariable(GateAllowListPolicy.WarningsFileVariable) is { Length: > 0 } path)
            File.AppendAllLines(path, problems);
    }

    /// <summary>A row leaves the table with the last reason that cites its issue.</summary>
    [Fact]
    public void AnIssueCarriedOnByTheBoard_IsStillCited() =>
        LegacyGateIssues.CarriedOn.Keys.Should().BeSubsetOf(CardImplementation.CitedItems().Keys);
}
