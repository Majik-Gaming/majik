using FluentAssertions;
using Majik.Core.Cards;
using Majik.Core.Layers;
using Majik.Core.Layers.Legacy;
using Majik.Core.Players.Agents;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

public sealed class StaticClauseCostTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void UntappedGroupBonusesKeepWarmReadsAllocationFree(int sources)
    {
        using var game = new TestGame();
        for (var i = 0; i < sources; i++) game.Place(game.Alice, "Castle");
        var host = (Permanent)game.Place(game.Alice, "Grizzly Bears");
        using var scope = game.Game.EnterScope();
        host.GetEffectiveToughness().Should().Be(2 + 2 * sources);
        var measured = 0;
        AllocationMeasurement.MeasureBytes(() => measured = host.GetEffectiveToughness()).AtMost(0);
        measured.Should().Be(2 + 2 * sources);
        host.Tap();
        host.GetEffectiveToughness().Should().Be(2);
        AllocationMeasurement.MeasureBytes(() => measured = host.GetEffectiveToughness()).AtMost(0);
        measured.Should().Be(2);

        var capture = LegacyBoard.CaptureForCombat(game.Game);
        var detached = LayerEngine.Compute(capture.Board, capture.Effects, out var work);
        detached[host.Ref].Toughness.Should().Be(2);
        work.TrialApplications.Should().Be(0);
        output.WriteLine($"Sources {sources}, dependency pairs {work.Pairs}, trials {work.TrialApplications}.");
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(10)]
    [InlineData(100)]
    public void TurnConditionsKeepWarmReadsAllocationFree(int sources)
    {
        using var game = new TestGame();
        var cards = new Permanent[100];
        for (var i = 0; i < cards.Length; i++)
            cards[i] = i < sources ? (Permanent)game.Place(game.Alice, "Hardy Veteran")
                : game.Place(game.Alice, new Creature("Fixture Veteran", "", 2, 2));

        game.SetTurn(game.Bob);
        using var scope = game.Game.EnterScope();
        var before = Fingerprint();
        before.Should().Be((200, 200));
        var measured = before;
        AllocationMeasurement.MeasureBytes(() => measured = Fingerprint()).AtMost(0);
        measured.Should().Be(before);
        if (sources == 0) AllocationMeasurement.MeasureBytes(() => StaticCombatPolicy.For(game.Alice)).AtMost(0);

        game.SetTurn(game.Alice);
        var on = Fingerprint();
        on.Should().Be((200, 200 + 2 * sources));
        AllocationMeasurement.MeasureBytes(() => measured = Fingerprint()).AtMost(0);
        measured.Should().Be(on);
        var capture = LegacyBoard.CaptureForCombat(game.Game);
        var detached = LayerEngine.Compute(capture.Board, capture.Effects, out var work);
        detached.Objects.Count(row => row.Now.Toughness == 4).Should().Be(sources);
        work.TrialApplications.Should().Be(0, "turn predicates do not read another part's characteristics");
        output.WriteLine($"Sources {sources}, recipients {sources}, dependency pairs {work.Pairs}, trials {work.TrialApplications}.");

        (int Power, int Toughness) Fingerprint()
        {
            var power = 0;
            var toughness = 0;
            foreach (var card in cards)
            {
                power += card.GetEffectivePower();
                toughness += card.GetEffectiveToughness();
            }
            return (power, toughness);
        }
    }
}
