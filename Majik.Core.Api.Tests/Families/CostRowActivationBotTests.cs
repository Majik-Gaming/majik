using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>A bot does not pay a counted cost with what it would rather keep.</summary>
public sealed class CostRowActivationBotTests
{
    private static TestGame Seats(int seats)
    {
        var game = new TestGame(carol: seats > 2 ? new() : null, dave: seats > 3 ? new() : null);
        game.SetTurn(game.Alice);
        for (var i = 0; i < 6; i++) game.Place(game.Alice, "Island", ZoneType.Library);
        return game;
    }

    private static Permanent Put(TestGame game, string name) => (Permanent)game.Place(game.Alice, name);

    private static bool Proposes(TestGame game, Permanent source) => ObjectCostActivationPolicy.WorthActivating(
        source.Abilities.OfType<ActivatedAbility>().Single(a => a is not IManaAbility), game.Alice, game.Context(game.Alice));

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TappingAttackersForACard_WaitsForTheEndOfTheTurnBeforeItsOwn(int seats)
    {
        using var game = Seats(seats);
        var dragon = Put(game, "Shimmer Dragon");
        var robots = new[] { Put(game, "Ornithopter"), Put(game, "Ornithopter") };
        foreach (var robot in robots) robot.ClearSummoningSickness();

        Proposes(game, dragon).Should().BeFalse("both could attack");
        var last = game.Players[^1];
        game.SetTurn(last, StepStateType.End);
        Proposes(game, dragon).Should().BeTrue("they untap before they are needed (CR 502.3)");
        if (seats > 2)
        {
            game.SetTurn(game.Players[1], StepStateType.End);
            Proposes(game, dragon).Should().BeFalse("another player's turn comes first");
        }

        game.SetTurn(game.Alice);
        Put(game, "Darksteel Relic");
        Put(game, "Darksteel Relic");
        Proposes(game, dragon).Should().BeTrue("two artifacts that can do nothing else pay");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ALandIsReturnedForACard_OnlyOnceItIsUsed(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        const string line = "{4}, Return a land you control to its owner's hand: Draw a card.";
        var family = new Majik.Core.CardText.Families.SimpleActivationFamily();
        var card = new Majik.Core.CardData.CardEntity { Name = "Cost Fixture", Layout = "normal", TypeLine = "Artifact", OracleText = line };
        var fixture = Majik.Core.Definitions.CardDefinition.Artifact("Cost Fixture", "{2}")
            .WithAbility(family.Define(family.Read(card, line)!)!.Value.Single());
        var soramaro = game.Place(game.Alice,
            (Permanent)Majik.Core.Definitions.DefinitionBuild.Build(fixture.Build(), game.Alice));
        var land = Put(game, "Forest");

        Proposes(game, soramaro).Should().BeFalse("an untapped land is still to be used");
        land.Tap();
        Proposes(game, soramaro).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void ACardIsDiscardedForLife_OnlyWhenTheLifeMatters(int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Alice, "Grizzly Bears", ZoneType.Hand);
        var peace = Put(game, "Peace of Mind");

        Proposes(game, peace).Should().BeFalse();
        game.Alice.LoseLife(game.Alice.LifeTotal - 3);
        Proposes(game, peace).Should().BeTrue();
    }
}
