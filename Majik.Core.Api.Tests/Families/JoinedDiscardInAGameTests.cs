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
        await game.ResolveAsync();

        Assert.Single(decisions.Entries, entry => entry.Decision is ChooseOne<ICard>
            { Context.Reason: DecisionReason.FromHand });
        Assert.Collection(discards, first => Assert.Same(target, first.Player), second =>
        {
            Assert.Same(target, second.Player);
            Assert.Same(chosen, second.Card);
        });
        Assert.Single(target.Zones.Hand.CardsView);
    }
}
