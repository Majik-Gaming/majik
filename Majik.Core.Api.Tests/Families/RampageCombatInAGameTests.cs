using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Combat;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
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

    // CR 506.4, 509.4, 702.23b: rampage and the rest of combat count the same creatures, whatever happened in response.
    [Theory]
    [InlineData("nothing", 8)]
    [InlineData("removed from combat", 6)]
    [InlineData("phased out", 6)]
    [InlineData("no longer a creature", 6)]
    [InlineData("other controller", 6)]
    [InlineData("left", 6)]
    [InlineData("another one put blocking", 10)]
    [InlineData("rampage lost", 8)]
    [InlineData("attacker removed from combat", 4)]
    public async Task TheCountIsTheListOfBlockersAsItResolves(string response, int power)
    {
        using var game = new TestGame(alice: new(Deck: ["Wastes"]), bob: new(Deck: ["Wastes"]));
        var attacker = (Permanent)game.Place(game.Alice, "Frost Giant");
        attacker.ClearSummoningSickness();
        var blockers = Enumerable.Range(0, 3).Select(_ => (Permanent)game.Place(game.Bob, "Ornithopter")).ToArray();
        var late = (Permanent)game.Place(game.Bob, "Ornithopter");
        var changed = blockers[0];
        var resolved = new List<int>();
        game.Services.EventBus.Subscribe<StackObjectResolvedEvent>(e =>
        {
            if (e.StackObject is TriggeredAbility { KeywordName: "Rampage" }) resolved.Add(attacker.GetEffectivePower());
        });
        game.Script(game.Alice).QueueAttackers(new CombatPlan([new AttackerDeclaration(attacker, game.Bob)]));
        game.Script(game.Bob).QueueBlockers(new BlockPlan([.. blockers.Select(b => new BlockerDeclaration(b, attacker))]));
        game.Script(game.Alice).QueuePriorityAt(StepStateType.DeclareBlockers, context =>
        {
            var combat = context.Combat!;
            var effects = game.Services.Effects;
            switch (response)
            {
                case "removed from combat": CombatStatus.RemoveFromCombat(changed); break;
                case "phased out": PhaseGroups.Apply([changed], []); break;
                case "no longer a creature": effects.Register(TypeEffects.NotACreature(changed)); break;
                case "other controller": effects.Register(ControlEffects.Gain(changed, game.Alice)); break;
                case "left": game.Leave(changed, ZoneType.Graveyard); break;
                case "another one put blocking": combat.PutBlocking(late, attacker); break;
                case "rampage lost": effects.Register(AbilityEffects.LoseAllUntilEndOfTurn(attacker)); break;
                case "attacker removed from combat": CombatStatus.RemoveFromCombat(attacker); break;
            }

            game.CheckStateBasedActions();
            combat.LiveBlockerCount(attacker).Should().Be(combat.BlockersOf(attacker).Count);
            return PriorityAction.Pass;
        });

        await game.RunTurnAsync(game.Alice);

        resolved.Should().Equal(power);
    }
}
