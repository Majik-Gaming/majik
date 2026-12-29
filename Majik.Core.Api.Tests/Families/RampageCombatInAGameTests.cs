using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;
using Xunit.Abstractions;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("NotAGuard", "Plays rampage during combat.")]
public sealed class RampageCombatInAGameTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(3, false)]
    [InlineData(3, true)]
    [InlineData(100, false)]
    public async Task EachInstanceUsesTheNumberOfBlockersBeyondTheFirst(int blockerCount, bool phaseOutBlocker)
    {
        using var game = new TestGame(alice: new(Deck: ["Wastes"]), bob: new(Deck: ["Wastes"]));
        var attacker = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Rampage bearer", "{0}", 0, 30)
                .WithKeyword("Rampage", 2).WithKeyword("Rampage", 3), game.Alice));
        var blockers = Enumerable.Range(0, blockerCount)
            .Select(_ => (Permanent)game.Place(game.Bob, "Ornithopter")).ToArray();
        var bonuses = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Rampage" })
                bonuses.Add(attacker.GetEffectivePower());
        });
        attacker.ClearSummoningSickness();
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, context =>
        {
            var combat = context.Combat!;
            var before = Fingerprint();
            var counted = -1;
            var bytes = AllocationMeasurement.MeasureBytes(() => { counted = combat.LiveBlockerCount(attacker); })
                .AtMost(1024 + 128 * blockerCount);
            counted.Should().Be(blockerCount);
            Fingerprint().Should().Be(before);
            output.WriteLine($"{blockerCount} blockers: {bytes:N0} bytes to count");
            if (phaseOutBlocker) PhaseGroups.Apply([blockers[0]], []);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        if (blockerCount == 0)
            bonuses.Should().BeEmpty();
        else
        {
            bonuses.Should().HaveCount(2);
            var liveBlockers = phaseOutBlocker ? blockerCount - 1 : blockerCount;
            bonuses[^1].Should().Be(5 * (liveBlockers - 1));
        }
        attacker.GetEffectivePower().Should().Be(0);
        attacker.GetEffectiveToughness().Should().Be(30);

        string Fingerprint() => StateFingerprint.Of(game.Players, game.Services.Stack, game.Services.Triggers.PendingCount);
    }
}
