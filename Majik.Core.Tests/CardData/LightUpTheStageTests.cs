using FluentAssertions;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Costs;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Tests.CardData;

public sealed class LightUpTheStageTests
{
    private const string Name = "Light Up the Stage";

    [Fact]
    public void LightUpTheStage_DispatchesViaNamedCardFactory()
    {
        using var game = new TestGame();
        var card = NamedCardFactory.Create(Name, game.Alice);

        card.Should().BeOfType<Sorcery>().Which.HasType(CardType.Sorcery).Should().BeTrue();
        card.Name.Should().Be(Name);
        card.ManaCost.Should().Be("{2}{R}");
        card.Owner.Should().BeSameAs(game.Alice);
        card.Controller.Should().BeSameAs(game.Alice);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public async Task Resolve_ExilesUpToTwoAndGrantsOnlyThoseCards(int librarySize)
    {
        using var game = new TestGame();
        var library = new[] { "Lightning Bolt", "Cathartic Reunion", "Plains" }.Take(librarySize)
            .Select(name => game.Place(game.Alice, name, ZoneType.Library)).ToArray();

        await Resolve(game);

        game.Alice.Zones.Exile.GetCards().Should().BeEquivalentTo(library.Take(2));
        game.Alice.Zones.Library.GetCards().Should().Equal(library.Skip(2));
        for (var i = 0; i < Math.Min(2, library.Length); i++)
        {
            var card = library[i];
            card.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
            card.RuntimeExileCastCost!.TotalValue.Should().Be(i + 1);
        }
    }

    [Fact]
    public async Task ThePermissionBelongsToTheCasterAndEndsWithTheirNextTurn()
    {
        using var game = new TestGame();
        var top = game.Place(game.Alice, "Lightning Bolt", ZoneType.Library);
        game.Place(game.Alice, "Plains", ZoneType.Library);
        game.Place(game.Alice, "Forest", ZoneType.Library);
        game.Place(game.Bob, "Island", ZoneType.Library);
        await Resolve(game);

        var alt = new ExileCastAlternativeCost("printed cost", top.RuntimeExileCastCost!);
        alt.CanCastFor(top, game.Alice).Should().BeTrue();
        alt.CanCastFor(top, game.Bob).Should().BeFalse();
        await game.BeginStepAsync(StepStateType.Cleanup);
        top.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
        await game.RunTurnAsync(game.Bob, turn: 2);
        top.RuntimeExileCastAllowedCaster.Should().BeSameAs(game.Alice);
        await game.RunTurnAsync(game.Alice, turn: 3);
        top.RuntimeExileCastAllowedCaster.Should().BeNull();
    }

    private static async Task Resolve(TestGame game)
    {
        game.SetTurn(game.Alice);
        var spell = game.Place(game.Alice, Name, ZoneType.Hand);
        game.AddMana(game.Alice, "2R");
        (await game.CastAsync(game.Alice, spell)).Should().BeTrue();
        await game.ResolveAsync();
    }
}
