using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Definitions;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class MaySacrificeInAGameTests
{
    private const string OnCast = "Whenever you cast an instant or sorcery spell";
    private const string Draw = "you may sacrifice another creature. If you do, draw a card";

    [Theory]
    [InlineData(2, "pay")]
    [InlineData(2, "decline")]
    [InlineData(2, "no other creature")]
    [InlineData(2, "blink")]
    [InlineData(2, "source gone")]
    [InlineData(4, "pay")]
    [InlineData(4, "decline")]
    [InlineData(4, "no other creature")]
    [InlineData(4, "blink")]
    [InlineData(4, "source gone")]
    public async Task TheOfferUsesTheBattlefieldWhenItResolves(int seats, string scenario)
    {
        using var game = New(seats);
        game.SetTurn(game.Alice);
        var source = Source(game);
        var fodder = scenario is "pay" or "decline" or "source gone"
            ? (Permanent)game.Place(game.Bob, "Grizzly Bears") : null;
        if (fodder is not null)
        {
            using var scope = game.Game.EnterScope();
            fodder.ChangeController(game.Alice);
        }
        var log = new DecisionLog();
        log.Attach(game.Game);
        await CastShock(game);
        var hand = game.Alice.Zones.Hand.Count;
        Assert.Empty(Offers(log));
        Assert.True(fodder is null || fodder.Zone == ZoneType.Battlefield);

        if (scenario is "blink" or "source gone")
        {
            game.Leave(source, ZoneType.Exile);
            if (scenario == "blink") game.MoveOntoBattlefield(game.Alice, source);
        }
        var pays = scenario is "pay" or "blink" or "source gone";
        game.Script(game.Alice).QueueYesNo(pays);
        await game.ResolveAsync();

        Assert.Equal(scenario == "no other creature" ? 0 : 1, Offers(log).Count());
        Assert.Equal(hand + (pays ? 1 : 0), game.Alice.Zones.Hand.Count);
        if (fodder is not null)
        {
            Assert.Equal(pays ? ZoneType.Graveyard : ZoneType.Battlefield, fodder.Zone);
            if (pays) Assert.Contains(fodder, game.Bob.Zones.Graveyard.CardsView);
        }
        Assert.Equal(scenario switch
        {
            "blink" => ZoneType.Graveyard,
            "source gone" => ZoneType.Exile,
            _ => ZoneType.Battlefield,
        }, source.Zone);
    }

    [Fact]
    public async Task AChoiceAmongOneHundredCreaturesCommitsOnlyTheChosenOne()
    {
        using var game = New(4);
        game.SetTurn(game.Alice);
        var source = Source(game);
        var creatures = Enumerable.Range(0, 100)
            .Select(_ => (Permanent)game.Place(game.Alice, "Grizzly Bears")).ToArray();
        var chosen = creatures[^1];
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueChoice(candidates =>
        {
            Assert.Equal(creatures.Length, candidates.Count);
            Assert.DoesNotContain(source, candidates);
            Assert.All(creatures, creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
            return [chosen];
        });

        await CastShock(game);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, chosen.Zone);
        Assert.All(creatures[..^1], creature => Assert.Equal(ZoneType.Battlefield, creature.Zone));
    }

    [Theory]
    [InlineData("you may sacrifice another creature. When you do, draw a card")]
    [InlineData("sacrifice it unless you sacrifice another creature")]
    [InlineData("you may sacrifice another creature: draw a card")]
    public void OtherSentenceShapesStayOutsideThePaymentRow(string text) =>
        Assert.Null(TriggerProductGame.TryFrame(OnCast, text));

    private static TestGame New(int seats)
    {
        var deck = new TestSeat(Deck: ScenarioKit.Library);
        return new(deck, deck, seats == 4 ? deck : null, dave: seats == 4 ? deck : null);
    }

    private static Permanent Source(TestGame game, string instruction = Draw) =>
        (Permanent)game.Place(game.Alice, DefinitionBuild.Build(
            CardDefinition.Creature("Fixture Sacrificer", "", 2, 4)
                .WithAbility(TriggerProductGame.Frame(OnCast, instruction)).Build(), game.Alice));

    private static Task CastShock(TestGame game) => ScenarioKit.Cast(game, game.Alice, "Shock", "R", game.Bob);

    private static IEnumerable<YesNo> Offers(DecisionLog log) =>
        log.Entries.Select(entry => entry.Decision).OfType<YesNo>().Where(question => question.Offer is not null);
}
