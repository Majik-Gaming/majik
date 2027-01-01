using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Invariants;

/// <summary>CR 602.2 — "Any player may activate this ability": an opponent's activation in a real game is no finding.</summary>
public sealed class SharedActivationInvariantTests
{
    [Theory]
    [InlineData("Flailing Manticore", StepStateType.PreCombatMain, false)]
    [InlineData("Flailing Ogre", StepStateType.PreCombatMain, false)]
    [InlineData("Flailing Soldier", StepStateType.PreCombatMain, false)]
    [InlineData("Quicksilver Wall", StepStateType.PreCombatMain, false)]
    [InlineData("Sailmonger", StepStateType.PreCombatMain, true)]
    [InlineData("Scandalmonger", StepStateType.PreCombatMain, true)]
    [InlineData("Warmonger", StepStateType.PreCombatMain, false)]
    [InlineData("Well of Knowledge", StepStateType.Draw, false)]
    public async Task AnOpponentsActivationIsNoFinding(string name, StepStateType step, bool targets)
    {
        var library = new TestSeat(Deck: Enumerable.Repeat("Island", 20).ToArray());
        using var game = new TestGame(alice: library, bob: library, playersGame: true);
        var source = game.Place(game.Alice, name);
        var monitor = new InvariantMonitor([new ActivationPermissionInvariant()]);
        monitor.Built(game.Game);
        var activations = game.Record<AbilityActivatedEvent>();
        var script = game.Script(game.Bob);
        script.QueuePriorityAt(step, _ =>
        {
            game.AddMana(game.Bob, "{4}");
            if (targets) script.QueueTargets([name == "Sailmonger" ? source : game.Alice]);
            return new PriorityAction.ActivateAbility(source.Abilities.OfType<ActivatedAbility>().First(), []);
        });
        game.SetAgent(game.Bob, monitor.Watch(script, game.Bob));

        await game.RunTurnAsync(game.Bob);
        monitor.GameEnded();

        activations.Should().ContainSingle().Which.Ability.Source.Should().BeSameAs(source);
        monitor.ChecksRun.Should().BeGreaterThan(0);
        monitor.Violations.Should().BeEmpty();
    }
}
