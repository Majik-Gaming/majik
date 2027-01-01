using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
public sealed class GainControlInAGameTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AStolenVehicleCanBeCrewedAndAttackBeforeControlExpires(bool fourSeats)
    {
        var seat = new TestSeat(Deck: ["Mountain", "Mountain"]);
        using var game = new TestGame(seat, seat, fourSeats ? seat : null, dave: fourSeats ? seat : null);
        var conscripts = game.Place(game.Alice, "Zealous Conscripts", ZoneType.Hand);
        var vehicle = (Permanent)game.Place(game.Bob, "Smuggler's Copter");
        var crew = vehicle.Abilities.OfType<ActivatedAbility>().Single(ability => ability.Label == "Crew 1");
        game.Place(game.Alice, "Grizzly Bears");
        var script = game.Script(game.Alice);
        script.QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            vehicle.Tap();
            game.AddMana(game.Alice, "4R");
            return new PriorityAction.CastSpell(conscripts, []);
        });
        script.QueueTargets([vehicle]);
        script.QueueYesNo(false); // Decline the Copter's attack trigger.
        script.QueuePriorityAt(StepStateType.BeginningOfCombat, _ =>
        {
            vehicle.Controller.Should().BeSameAs(game.Alice);
            vehicle.IsTapped.Should().BeFalse();
            vehicle.IsEffectivelyCreature().Should().BeFalse();
            return new PriorityAction.ActivateAbility(crew, []);
        });
        IReadOnlyList<Permanent> offered = [];
        script.QueueAttackers(eligible =>
        {
            offered = [.. eligible];
            return eligible.Contains(vehicle)
                ? new CombatPlan([new AttackerDeclaration(vehicle, game.Bob)])
                : CombatPlan.None;
        });

        var startingLife = game.Bob.LifeTotal;
        await game.RunTurnAsync(game.Alice, turn: 2);

        offered.Should().Contain(vehicle, "CR 611.2c and 702.10b: the noncreature permanent already received haste");
        game.Bob.LifeTotal.Should().Be(startingLife - 3);
        vehicle.Controller.Should().BeSameAs(game.Bob, "CR 514.2");
        vehicle.IsTapped.Should().BeTrue();
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ThePrintedDurationDeterminesWhatHappensWhenTheSourceChangesHands(bool whileControlled,
        bool leavesBeforeResolution)
    {
        var words = "gain control of target creature for as long as " + (whileControlled
            ? "you control this creature" : "this creature remains on the battlefield");
        var host = TriggeredLineFamily.Host("this creature");
        var grammar = Grammar.Engine.Start(host);
        var gain = GainControlRow.ReadControl(new Phrase(words, host), grammar);
        Assert.NotNull(gain);
        var frame = new TriggeredAbilityDef(new TriggerDef.EntersSelf(), gain, Seq.Of(grammar.Targets[0]));

        using var game = new TestGame(carol: new());
        var you = game.Alice;
        var opponent = game.Bob;
        var third = game.Players[2];
        var target = (Permanent)game.Place(opponent, "Grizzly Bears");
        var source = (Permanent)DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Keeper", "", 1, 1).WithAbility(frame).Build(), you);
        game.Script(you).QueueTargets([target]);
        game.Enter(you, source);
        if (leavesBeforeResolution) game.Leave(source, ZoneType.Exile);
        await game.ResolveAsync();

        if (leavesBeforeResolution)
        {
            Assert.Same(opponent, target.Controller);
            return;
        }

        game.Services.Effects.ExpireEndOfTurn();
        Assert.Same(you, target.Controller);
        source.ChangeController(third);
        Assert.Same(whileControlled ? opponent : you, target.Controller);
        source.ChangeController(you);
        Assert.Same(whileControlled ? opponent : you, target.Controller);
        game.Leave(source, ZoneType.Exile);
        Assert.Same(opponent, target.Controller);
    }
}
