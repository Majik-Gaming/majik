using FluentAssertions;
using Majik.Bot.Evaluation;
using Majik.Bot.Search;
using Majik.Core.CardData;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Bot.Tests.Search;

public sealed class CounterCostOfferTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheBotChecksPaymentAndTheLibraryBeforeOfferingTheDraw(int seats)
    {
        using var game = new TestGame(carol: seats >= 3 ? new() : null, dave: seats == 4 ? new() : null);
        game.SetTurn(game.Alice);
        const string line = "{2}, {T}, Put a page counter on this artifact: Draw a card.";
        var card = new CardEntity { Name = "Cost Fixture", Layout = "normal", TypeLine = "Artifact", OracleText = line };
        var family = new SimpleActivationFamily();
        var fixture = CardDefinition.Artifact(card.Name, "{2}").WithAbility(family.Define(family.Read(card, line)!)!.Value.Single());
        var source = game.Place(game.Alice, (Permanent)DefinitionBuild.Build(fixture.Build(), game.Alice));
        bool Offered() => LegalActionEnumerator.ForPriority(game.Context(game.Alice), game.Alice)
            .OfType<PriorityAction.ActivateAbility>().Any(a => ReferenceEquals(a.Ability.Source, source));

        game.AddMana(game.Alice, "2");
        Offered().Should().BeFalse("the library is empty");
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        Offered().Should().BeTrue();

        // Search replays a move from the root. No pending activation has to be copied.
        var root = SimState.Capture(game.Players, game.Alice, 1, PhaseStateType.PreCombatMain,
            game.Alice, step: StepStateType.PreCombatMain);
        var simulator = new EngineSimulator(ArchetypeWeights.ForArchetype("Burn"));
        var move = simulator.Advance(root, []).LegalMoves.Single(m => m.PriorityAction is PriorityAction.ActivateAbility);
        var (_, sandbox) = simulator.AdvanceWithSandbox(root, [move]);
        var copy = (Permanent)sandbox.State.CardMap[source.InstanceId];
        copy.IsTapped.Should().BeTrue();
        copy.Counters.Count(CounterType.Page).Should().Be(1);
        sandbox.State.PlayerFor(game.Alice).Zones.Hand.Count.Should().Be(1);
        game.Alice.Zones.Hand.Count.Should().Be(0);
        source.IsTapped.Should().BeFalse();

        game.Place(game.Bob, "Solemnity");
        Offered().Should().BeFalse("a prohibition makes the cost unpayable");
        source.Counters.Count(CounterType.Page).Should().Be(0);
    }
}
