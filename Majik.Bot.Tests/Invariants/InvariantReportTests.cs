using FluentAssertions;
using Majik.Bot.Tests.FullGameGate;
using Xunit;

namespace Majik.Bot.Tests.Invariants;

/// <summary>
/// The gate's invariant notes become annotations, of which GitHub shows only a
/// step's first 10: the first note says how many keys are new, of which kinds.
/// </summary>
public class InvariantReportTests
{
    [Fact]
    public void TheFirstNote_CountsEveryNewKeyByRuleAndKind()
    {
        var names = Enumerable.Range(0, 12).Select(i => $"card-appeared|Card {i}").Append("card-vanished|Card 0");
        var result = new GateGameResult(new GateGame("Yawg", "Yawg", 0), new Dictionary<string, string>(), TimeSpan.Zero, 1)
        {
            Violations = names.Select(kind => new InvariantViolation("400.1", kind, 1, "Draw", "detail")).ToList(),
        };

        InvariantReport.AllowListNotes([result])[0].Should()
            .StartWith("NEW invariant violation keys: 13 (400.1|card-appeared x12, 400.1|card-vanished x1)");
    }
}
