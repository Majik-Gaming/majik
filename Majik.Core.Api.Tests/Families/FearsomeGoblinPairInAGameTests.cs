
using Majik.Core.Abilities;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.CardText;
using Majik.Core.Counters;
using Majik.Core.Stack;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class FearsomeGoblinPairInAGameTests
{
    private const string Card = "Fearsome Goblin Pair";

    [Fact]
    public void PrintedDeathAbilityGenerates()
    {
        var row = EmbeddedCardRepository.Shared.GetByName(Card)!;
        var result = DefinitionGenerator.Generate(row);
        Assert.True(result.Card is not null, string.Join("\n", result.Refusals));
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheControllerAtDeathAmassesOncePerFiring(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new TestSeat() : null,
            dave: seats == 4 ? new TestSeat() : null);
        var pair = (Permanent)game.Place(game.Alice, Card);
        using (game.Game.EnterScope()) pair.ChangeController(game.Bob);
        game.Leave(pair, ZoneType.Graveyard);

        using (game.Game.EnterScope())
        {
            game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
            var trigger = Assert.Single(game.Services.Stack.TargetableEntries().OfType<StackEntry>(),
                entry => entry.Object is TriggeredAbility);
            Assert.Same(game.Bob, trigger.Controller);
            Assert.NotNull(OntoTheStack.TryCopyTrigger(game.Services.Stack, trigger, game.Bob, game.Services.EventBus));
        }

        await game.ResolveAsync();

        var army = Assert.Single(game.Bob.Zones.Battlefield.GetCards().OfType<Permanent>(),
            permanent => permanent.HasSubtype(CardSubtype.Army));
        Assert.True(army.HasSubtype(CardSubtype.Goblin));
        Assert.Equal(8, army.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Empty(game.Alice.Zones.Battlefield.GetCards());
    }

    [Fact]
    public async Task ExileDoesNotAmass()
    {
        using var game = new TestGame();
        var pair = game.Place(game.Alice, Card);
        game.Leave(pair, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Empty(game.Alice.Zones.Battlefield.GetCards());
    }
}
