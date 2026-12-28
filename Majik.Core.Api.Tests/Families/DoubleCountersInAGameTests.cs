using Majik.Core.Cards;
using Majik.Core.Counters;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Primitives;
using Majik.Core.Services;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class DoubleCountersInAGameTests
{
    internal const string Head = "Whenever you draw your second card each turn";
    internal const string Instruction = "double the number of each kind of counter on target artifact or creature you control";

    [Theory]
    [InlineData(2, false)]
    [InlineData(4, true)]
    public async Task SecondDrawDoublesTheKindsAlreadyOnTheChosenPermanent(int seats, bool replacement)
    {
        using var game = seats == 2
            ? new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library))
            : new TestGame(alice: new(Deck: ScenarioKit.Library), bob: new(Deck: ScenarioKit.Library),
                carol: new(Deck: ScenarioKit.Library), dave: new(Deck: ScenarioKit.Library));
        var you = game.Alice;
        game.SetTurn(you);
        Draw(game, you);

        var frame = Assert.IsType<TriggeredAbilityDef>(TriggerProductGame.TryFrame(Head, Instruction));
        game.Place(you, (Card)DefinitionBuild.Build(CardDefinition.Creature("Fixture Artificer", "", 2, 4)
            .WithAbility(frame).Build(), you));
        var target = Assert.IsAssignableFrom<Permanent>(game.Place(you, "Sol Ring"));
        var other = Assert.IsAssignableFrom<Permanent>(game.Place(game.Bob, "Sol Ring"));
        using (game.Game.EnterScope())
        {
            CountersService.Add(target, CounterType.Charge, 2);
            CountersService.Add(target, CounterType.PlusOnePlusOne, 1);
        }

        if (replacement) game.Place(you, "Doubling Season");
        var placements = game.Record<CounterAddedEvent>();
        var choices = 0;
        game.Script(you).OtherTargets = request =>
        {
            choices++;
            Assert.Contains(target, request.LegalCandidates);
            Assert.DoesNotContain(other, request.LegalCandidates);
            return [target];
        };
        Draw(game, you);
        Draw(game, you);
        await game.ResolveAsync();

        Assert.Equal(1, choices);
        Assert.Equal(replacement ? 6 : 4, target.Counters.Count(CounterType.Charge));
        Assert.Equal(replacement ? 3 : 2, target.Counters.Count(CounterType.PlusOnePlusOne));
        Assert.Equal(2, placements.Count);
    }

    private static void Draw(TestGame game, Player player)
    {
        using var scope = game.Game.EnterScope();
        Assert.Single(Fx.DrawCardsForTests(player, 1));
    }
}
