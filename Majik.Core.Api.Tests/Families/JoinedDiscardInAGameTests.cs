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

public sealed class JoinedDiscardInAGameTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(4)]
    [InlineData(100)]
    public async Task MindSludgeCountsSwampsWhenItResolves(int handSize)
    {
        using var game = new TestGame(seed: 17);
        game.SetTurn(game.Alice);
        game.Place(game.Alice, "Swamp");
        for (var card = 0; card < handSize; card++) game.Place(game.Bob, "Forest", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);

        await ScenarioKit.Cast(game, game.Alice, "Mind Sludge", "4B", game.Bob);
        game.Place(game.Alice, "Swamp");
        await game.ResolveAsync();

        var prompts = decisions.Entries.Select(entry => entry.Decision).OfType<ChooseSome<ICard>>().ToArray();
        if (handSize <= 2)
        {
            Assert.Empty(prompts);
        }
        else
        {
            var prompt = Assert.Single(prompts);
            Assert.Equal(DecisionReason.FromHand, prompt.Context.Reason);
            Assert.Equal((2, 2), (prompt.Min, prompt.Max));
            Assert.Equal(handSize, prompt.Options.Count);
        }

        Assert.Equal(Math.Min(2, handSize), discards.Count);
        Assert.All(discards, discard => Assert.Same(game.Bob, discard.Player));
        if (discards.Count == 2)
        {
            Assert.NotNull(discards[0].Together);
            Assert.Same(discards[0].Together, discards[1].Together);
        }
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task StuporAsksTheTargetOnlyAfterTheRandomDiscard(int seats)
    {
        const string name = "Stupor";
        var read = DefinitionGenerator.Generate(EmbeddedCardRepository.Shared.GetByName(name)!);
        Assert.True(read.Card is not null, string.Join("; ", read.Refusals));
        using var table = TestGame.AtLeastSeats(seats);
        using var game = new TestGame(seed: 17, definitions: new Dictionary<string, CardDefinition>
        {
            [name] = read.Card!.Definition,
        });
        game.SetTurn(game.Alice);
        var target = game.Players.Last();
        game.Place(target, "Swamp", ZoneType.Hand);
        game.Place(target, "Forest", ZoneType.Hand);
        game.Place(target, "Island", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();
        var decisions = new DecisionLog();
        decisions.Attach(game.Game);
        ICard? chosen = null;
        game.Script(target).QueueFromHand(options =>
        {
            var first = Assert.Single(discards);
            Assert.Equal(2, options.Count);
            Assert.DoesNotContain(first.Card, options);
            return chosen = options.Last();
        });

        await ScenarioKit.Cast(game, game.Alice, name, "2B", target);
        var spell = Assert.IsType<Majik.Core.Spells.Spell>(game.Services.Stack.Top);
        Assert.Same(target, Assert.Single(spell.ChosenTargets));
        await game.ResolveAsync();

        Assert.Single(decisions.Entries, entry => entry.Decision is ChooseOne<ICard>
            { Context.Reason: DecisionReason.FromHand });
        Assert.Collection(discards, first => Assert.Same(target, first.Player), second =>
        {
            Assert.Same(target, second.Player);
            Assert.Same(chosen, second.Card);
        });
        Assert.NotSame(discards[0].Together, discards[1].Together);
        Assert.Single(target.Zones.Hand.CardsView);
    }

    // CR 400.7, 701.9a: a card that left and came back is a different object from the one offered.
    [Fact]
    public async Task ACardThatReturnsDuringTheChoiceIsNotDiscardedAsItsFormerObject()
    {
        using var game = new TestGame();
        var card = game.Place(game.Bob, "Island", ZoneType.Hand);
        for (var i = 0; i < 3; i++) game.Place(game.Bob, "Forest", ZoneType.Hand);
        game.Script(game.Bob).QueueChoice(options =>
        {
            var offered = card.Ref;
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile, game.Bob);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Hand, game.Bob);
            Assert.NotEqual(offered, card.Ref);
            return [card, options.First(option => option != card)];
        });
        var discards = game.Record<DiscardedEvent>();

        await ScenarioKit.Cast(game, game.Alice, "Mind Drain", "2B", game.Bob);
        await game.ResolveAsync();

        Assert.Equal("Forest", Assert.Single(discards).Card.Name);
        Assert.Equal(ZoneType.Hand, card.Zone);
    }

    // CR 707.10: copying the spell spends no mana, even though the original used all five colors.
    [Fact]
    public async Task ACopyDoesNotCountTheColorsSpentOnTheOriginal()
    {
        using var game = new TestGame();
        for (var i = 0; i < 10; i++) game.Place(game.Bob, "Forest", ZoneType.Hand);
        var discards = game.Record<DiscardedEvent>();

        await ScenarioKit.CastAndCopy(game, game.Alice, game.Alice, "Arcane Omens", "WUBRG", game.Bob);

        Assert.Equal(5, discards.Count);
        Assert.Single(discards.Select(discard => discard.Together).Distinct());
    }
}
