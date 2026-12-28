using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed partial class OptionalTopRevealInAGameTests
{
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task BotsCanTakeAnArtifactTheyKeptOrOfferToRevealAnUnknownTop(bool shipped, bool seen)
    {
        using var game = NewGame(4, seen ? ["Forest", Artifact, "Island"] : ["Forest", "Island", Artifact]);
        var you = game.Alice;
        var source = Prepare(game, you);
        Flood(game, you);
        game.SetTurn(game.Players[^1], StepStateType.End);
        IPlayerAgent bot = shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent();
        game.SetAgent(you, bot);
        var revealed = game.Record<CardRevealedEvent>();

        var action = Assert.IsType<PriorityAction.ActivateAbility>(await bot.ChoosePriorityActionAsync(game.Context(you)));
        Assert.Same(Ability(source), action.Ability);
        Assert.True(await game.ActAsync(you, action));
        await game.ResolveAsync();

        Assert.Equal(Artifact, Assert.Single(you.Zones.Hand.CardsView).Name);
        Assert.Equal(Artifact, Assert.Single(revealed, e => e.Viewers is null).Card.Name);
        Assert.Equal(seen ? 1 : 2, you.Zones.Graveyard.CardsView.Count);
        Assert.Equal(0, Counters(source));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABotOffersAnUnseenTopWithoutKnowingWhatItIs(bool shipped)
    {
        using var game = NewGame(4, "Forest", "Island", "Mountain");
        var you = game.Alice;
        var source = Prepare(game, you);
        Flood(game, you);
        game.SetAgent(you, shipped ? BotSeat.Create(you, "Default", 618, "heuristic") : new HeuristicBotAgent());
        var revealed = game.Record<CardRevealedEvent>();

        Assert.True(await game.ActivateAsync(you, Ability(source)));
        await game.ResolveAsync();

        // A bot that had looked at the hidden card would have declined.
        Assert.Equal("Mountain", Assert.Single(revealed, e => e.Viewers is null).Card.Name);
        Assert.Equal(2, Counters(source));
    }

    // With this many lands the shipped bot puts every land it looks at into the graveyard.
    private static void Flood(TestGame game, Player player)
    {
        for (var i = 0; i < 5; i++) game.Place(player, "Forest");
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task ABotShortOfLandsStillKeepsTheLandItSaw(int seats)
    {
        using var game = NewGame(seats, "Counterspell", "Grizzly Bears", "Island", "Forest", "Forest");
        var you = game.Alice;
        var looked = you.Zones.Library.CardsView.Take(3).ToArray();
        game.Place(you, "Forest");
        game.SetAgent(you, BotSeat.Create(you, "Default", 618, "heuristic"));
        game.AddMana(you, "G");

        Assert.True(await game.CastAsync(you, game.Place(you, "Elven Farsight", ZoneType.Hand)));
        await game.ResolveAsync();

        Assert.Same(looked[1], Assert.Single(you.Zones.Hand.CardsView));
        Assert.Same(looked[2], you.Zones.Library.CardsView[0]);
        Assert.Same(looked[0], you.Zones.Library.CardsView[^1]);
    }
}
