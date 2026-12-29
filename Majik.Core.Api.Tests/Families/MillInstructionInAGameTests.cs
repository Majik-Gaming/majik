using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Definitions;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MillInstructionInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task DesperateBloodseekerMillsTheChosenPlayersTopTwoCards(int seats)
    {
        const string name = "Desperate Bloodseeker";
        var reading = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(reading.Card is not null, string.Join("; ", reading.Refusals));

        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = reading.Card!.Definition,
        });
        var target = game.Players.Last();
        var keep = game.Place(game.Alice, "Mountain", ZoneType.Library);
        game.Place(target, "Forest", ZoneType.Library);
        game.Place(target, "Island", ZoneType.Library);
        game.Place(target, "Swamp", ZoneType.Library);
        var before = target.Zones.Library.GetCards().ToArray();
        game.Script(game.Alice).QueueTargets([target]);

        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(before.Take(2), target.Zones.Graveyard.GetCards());
        Assert.Same(before[2], Assert.Single(target.Zones.Library.GetCards()));
        Assert.Same(keep, Assert.Single(game.Alice.Zones.Library.GetCards()));
    }
}
