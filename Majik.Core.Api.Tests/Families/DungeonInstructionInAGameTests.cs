using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DungeonInstructionInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AStolenSkeletonsDeathAdvancesItsLastControllersDungeonAfterItReturns(int seats)
    {
        const string name = "Clattering Skeletons";
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = Assert.Single(PrintedLines.Of(row), line => line.Number == 1);
        var builder = CardDefinition.Creature(name, "{3}{B}", 4, 3);
        if (DefinitionGenerator.ReadPermanentLine(row, line) is { } reading)
            foreach (var ability in reading.Abilities) builder.WithAbility(ability);

        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = builder.Build() });
        var skeletons = game.Place(game.Alice, name);
        var moves = game.Record<VentureMarkerMovedEvent>();
        game.SetTurn(game.Alice);
        game.Script(game.Bob).QueueMode(0);
        using (game.Game.EnterScope())
        {
            skeletons.ChangeController(game.Bob);
            game.Services.Zones.MoveCard(skeletons, ZoneType.Battlefield, ZoneType.Graveyard);
        }
        game.MoveOntoBattlefield(game.Alice, skeletons);
        await game.ResolveAsync();

        Assert.Same(game.Bob, Assert.Single(moves).Player);
        Assert.Equal(1, game.Bob.Venture.VenturesThisTurn);
        Assert.Null(game.Alice.Venture.Current);
        Assert.Same(game.Alice, skeletons.Controller);
    }
}
