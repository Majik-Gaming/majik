using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Majik.Core.Api.Tests.WholeCards.OwnCardRows("private hands and answers during grouped and replayed discards")]
public sealed partial class PlayersDiscardInAGameTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheTargetChoosesTheCardsTheyDiscard(int seats)
    {
        const string name = "Abyssal Horror";
        var card = EmbeddedCardRepository.Shared.GetByName(name)!;
        var read = DefinitionGenerator.Generate(card);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));

        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition>
        {
            [name] = read.Card!.Definition,
        });
        var target = game.Players.Last();
        var keep = game.Place(target, "Swamp", ZoneType.Hand);
        var giveUp = game.Place(target, "Forest", ZoneType.Hand);
        var alsoGiveUp = game.Place(target, "Island", ZoneType.Hand);
        var discarded = game.Record<DiscardedEvent>();
        game.Script(target).QueueFromHand(options =>
        {
            Assert.Equal(new[] { keep.Name, giveUp.Name, alsoGiveUp.Name }, options.Select(card => card.Name));
            return giveUp;
        });
        game.Script(target).QueueFromHand(_ => alsoGiveUp);
        game.Script(game.Alice).QueueTargets([target]);
        await game.EnterAsync(game.Alice, name);
        await game.ResolveAsync();

        Assert.Equal(new[] { giveUp.Name, alsoGiveUp.Name }, discarded.Select(item => item.Card.Name));
        Assert.Equal(ZoneType.Hand, keep.Zone);
    }

    [Fact]
    public async Task FourPlayersFinishTheirPrivateChoicesInTurnOrderBeforeAnyoneDiscards()
    {
        const string name = "Delirium Skeins";
        var read = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        using var table = TestGame.AtLeastSeats(4);
        using var game = new TestGame(definitions: new Dictionary<string, CardDefinition> { [name] = read.Card!.Definition });
        game.SetTurn(game.Bob);
        DiscardInstructionGame.FillHands(game);
        var events = game.Record<DiscardedEvent>();
        var asked = new List<Majik.Core.Players.Player>();
        foreach (var seat in game.Players)
            for (var i = 0; i < 3; i++)
                game.Script(seat).QueueFromHand(options =>
                {
                    Assert.All(options, card => Assert.Same(seat, card.Owner));
                    Assert.All(game.Players, player => Assert.Equal(5, player.Zones.Hand.Count));
                    Assert.Empty(events);
                    asked.Add(seat);
                    return options.Last();
                });

        await ScenarioKit.Cast(game, game.Bob, name, "2B");
        await game.ResolveAsync();

        var turnOrder = game.Players.Skip(1).Append(game.Players[0]);
        Assert.Equal(turnOrder.SelectMany(seat => Enumerable.Repeat(seat, 3)), asked);
        Assert.Equal(12, events.Count);
        Assert.Single(events.Select(item => item.Together).Distinct());
    }

    private static IReadOnlyDictionary<string, CardDefinition> ReadCard(string name)
    {
        var read = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        return new Dictionary<string, CardDefinition> { [name] = read.Card!.Definition };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task MindRotWithTooFewCardsDiscardsTheWholeHandWithoutAsking(int hand)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        if (hand == 1) game.Place(game.Bob, "Swamp", ZoneType.Hand);
        var log = new DecisionLog();
        log.Attach(game.Game);
        var discarded = game.Record<DiscardedEvent>();

        await ScenarioKit.Cast(game, game.Alice, "Mind Rot", "2B", game.Bob);
        await game.ResolveAsync();

        Assert.Equal(hand, discarded.Count);
        Assert.DoesNotContain(log.Entries, item => item.Decision is ChooseOne<ICard>
            { Context.Reason: DecisionReason.FromHand });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheTriggerControllerMayDeclineAfterChoosingTheOpponent(bool accepts)
    {
        using var game = new TestGame();
        DiscardInstructionGame.FillHands(game);
        game.Script(game.Alice).QueueTargets([game.Bob]);
        game.Script(game.Alice).QueueYesNo(accepts);
        var discarded = game.Record<DiscardedEvent>();

        await game.EnterAsync(game.Alice, "Ebon Dragon");
        await game.ResolveAsync();

        Assert.Single(game.Script(game.Alice).TargetRequestsSeen);
        Assert.Equal(accepts ? 1 : 0, discarded.Count);
        Assert.All(discarded, item => Assert.Same(game.Bob, item.Player));
    }
}
