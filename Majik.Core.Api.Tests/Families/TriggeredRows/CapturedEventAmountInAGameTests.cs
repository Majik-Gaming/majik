using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Primitives;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class CapturedEventAmountInAGameTests
{
    internal const string Discard = "Whenever you discard one or more cards";
    internal const string Counters = "put that many +1/+1 counters on this creature";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TwoWaitingDiscardBatchesKeepTheirOwnAmounts(int seats)
    {
        using var game = new TestGame(carol: seats == 4 ? new() : null, dave: seats == 4 ? new() : null);
        var frame = TriggerProductGame.Frame(Discard, Counters);
        var definition = CardDefinition.Creature("Discard Witness", "", 1, 4).WithAbility(frame).Build();
        var source = (Permanent)game.Place(game.Alice, (Card)DefinitionBuild.Build(definition, game.Alice));
        var first = game.Place(game.Alice, "Plains", ZoneType.Hand);
        var second = game.Place(game.Alice, "Island", ZoneType.Hand);
        var third = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Place(game.Alice, "Forest", ZoneType.Hand);

        var placements = new List<int>();
        game.Services.EventBus.Subscribe<CounterAddedEvent>(_ => placements.Add(source.Counters.Count(CounterType.PlusOnePlusOne)));
        using (game.Game.EnterScope())
        {
            Assert.Equal(2, DiscardChoice.Together([first, second]));
            Assert.Equal(1, DiscardChoice.Together([third]));
        }

        Assert.Equal(new int?[] { 2, 1 }, game.Services.Triggers.QueuedSince(0)
            .OfType<TriggeredAbility>().Select(ability => ability.TriggeringAmount));
        await game.ResolveAsync();

        Assert.Equal(new[] { 1, 3 }, placements.Distinct());
        Assert.Equal(1, game.Alice.Zones.Hand.Count);
    }
}
