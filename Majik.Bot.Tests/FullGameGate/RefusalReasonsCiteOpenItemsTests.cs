using FluentAssertions;
using Majik.Core.CardData;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Bot.Tests.FullGameGate;

/// <summary>
/// #4156 review — a refusal reason a player sees names the
/// item that tracks the gap. That item must be open: a closed item leaves the
/// player pointed at finished work. Runs in the full-game gate step, which
/// has the token to read item states (as the gate's allow-list lookup,
/// #4215). Unreadable states warn in the regular gate and fail in the Project pilot.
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
            switch (states.IsOpen(issue))
            {
                case false: closed.Add($"#{issue} ({where})"); break;
                case null: unknown.Add(issue); break;
            }
        }

        if (unknown.Count > 0 && !states.ProjectPilotActive)
        {
            var warning = $"Refusal reasons: could not read the state of {string.Join(", ", unknown.Select(n => $"#{n}"))}.";
            _output.WriteLine(warning);
            if (Environment.GetEnvironmentVariable(GateAllowListPolicy.WarningsFileVariable) is { Length: > 0 } path)
                File.AppendAllLines(path, new[] { warning });
        }
        closed.Should().BeEmpty("a refusal reason cites an open item; re-point it to the open item for its class");
        if (states.ProjectPilotActive)
            unknown.Should().BeEmpty("the Project pilot requires a known state for every refusal citation");
    }
}
