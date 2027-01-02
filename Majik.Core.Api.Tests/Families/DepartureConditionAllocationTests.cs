using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Game;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed class DepartureConditionAllocationTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(100)]
    public void AnInitiallyFalseConditionUsesOnlyTheExistingDepartureStamp(int deaths)
    {
        const string oldLine = "Whenever a creature an opponent controls dies";
        const string newLine = "Whenever a creature dies";
        var before = Measure(oldLine, "draw a card", deaths);
        var after = Measure(newLine, "if it had a +1/+1 counter on it, draw a card", deaths);
        Assert.Equal(before.Fingerprint, after.Fingerprint);
        var plain = before.Bytes.ForGrowthBaseline($"{deaths} deaths outside the trigger's filter.");
        var conditional = after.Bytes.AtMost(plain + deaths * 56,
            $"{deaths} deaths with a false condition against {plain:N0} bytes without one.");
        output.WriteLine($"{deaths} deaths: {plain:N0} bytes without the condition and {conditional:N0} bytes with it");
    }

    private static (AllocationMeasurement.Samples Bytes, string Fingerprint) Measure(string trigger, string instruction, int deaths)
    {
        TestGame? game = null;
        Permanent[] leaving = [];
        var frame = TriggerProductGame.Frame(trigger, instruction);
        try
        {
            Action move = () => DiesDrawProof.Kill(game!, leaving);
            var bytes = AllocationMeasurement.MeasureBytes(move, beforeEachPass: () =>
            {
                game?.Dispose();
                using var ids = DeterministicIdScope.Push(new DeterministicIdSource(356322359));
                game = new TestGame();
                var card = CardDefinition.Creature("Fixture Watcher", "", 2, 8).WithAbility(frame).Build();
                game.Place(game.Alice, (Card)DefinitionBuild.Build(card, game.Alice));
                leaving = Enumerable.Range(0, deaths)
                    .Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
            });
            Assert.Equal(0, game!.Services.Triggers.PendingCount);
            return (bytes, StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount));
        }
        finally
        {
            game?.Dispose();
        }
    }
}
