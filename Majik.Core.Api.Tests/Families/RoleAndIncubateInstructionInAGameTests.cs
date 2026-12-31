using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class RoleAndIncubateInstructionInAGameTests
{
    // CR 603.10a, 608.2h, 701.53a: use the creature's last power, including its counters.
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task IncubatingForThePowerOfTheCreatureThatDied(int seats)
    {
        using var floor = TestGame.AtLeastSeats(seats);
        using var game = new TestGame();
        var printed = EmbeddedCardRepository.Shared.GetByName("Furnace Gremlin")!;
        var line = PrintedLines.Of(printed).Single(line => line.Text.Contains("incubate", StringComparison.Ordinal));
        var body = CardDefinition.Creature("Incubate fixture", "{R}", 2, 2);
        if (new TriggeredLineFamily().Read(printed, line) is { } read
            && TriggeredLineFamily.Frame(read) is TriggeredAbilityDef trigger)
            body.WithAbility(trigger);
        var creature = game.Enter(game.Alice, (Permanent)DefinitionBuild.Build(body.Build(), game.Alice));
        CountersService.Add(creature, CounterType.PlusOnePlusOne);
        game.Leave(creature, ZoneType.Graveyard);
        await game.ResolveAsync();

        var incubator = Assert.Single(game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>(), p => p.IsToken);
        Assert.Equal("Incubator Token", incubator.Name);
        Assert.Equal(3, incubator.Counters.Count(CounterType.PlusOnePlusOne));
    }
}
