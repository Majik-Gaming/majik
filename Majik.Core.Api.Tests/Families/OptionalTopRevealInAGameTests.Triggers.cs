using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Events;
using Majik.Core.StateMachine;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalTopRevealInAGameTests
{
    internal const string Omen = "Baneful Omen";

    [Fact]
    public async Task BanefulOmenOffersOnePrivateChoiceToItsController()
    {
        var table = LiveTable.Create(new Seat(Battlefield: [Omen],
            Library: Enumerable.Repeat("Wear // Tear", 12).ToArray(), Wastes: 0), new Seat());
        using var game = table.Facade;
        table.YesNoAnswer = false;
        var shown = new List<CardRevealedEvent>();
        game.EventBus.Subscribe<CardRevealedEvent>(shown.Add);

        await table.RunAsync(_ => null);

        Assert.Empty(table.Problems);
        var offer = Assert.Single(table.Prompts, p => p.YesNoView is not null);
        Assert.Equal(table.Alice.Id, offer.PlayerId);
        Assert.Equal("Reveal the top card of your library?", offer.YesNoView!.Question);
        Assert.Empty(shown);
        Assert.All(game.Seats, player => Assert.Equal(20, player.LifeTotal));
    }

    [Theory, SecondEffectCase]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task TheRevealedSplitCardSuppliesItsCombinedManaValue(int seats, bool reveal)
    {
        using var game = NewGame(seats, "Wear // Tear");
        var you = game.Alice;
        game.Place(you, Omen);
        game.SetTurn(you);
        game.Script(you).QueueYesNo(reveal);
        var shown = game.Record<CardRevealedEvent>();

        await game.BeginStepAsync(StepStateType.End);

        Assert.All(game.Players.Skip(1), opponent => Assert.Equal(reveal ? 17 : 20, opponent.LifeTotal));
        Assert.Equal(20, you.LifeTotal);
        Assert.Equal(reveal ? 1 : 0, shown.Count);
        Assert.Equal("Wear // Tear", Assert.Single(you.Zones.Library.CardsView).Name);
    }
}
