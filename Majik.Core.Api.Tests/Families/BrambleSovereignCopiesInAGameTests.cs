using Majik.Bot;
using Majik.Core.Cards;
using Majik.Core.Effects;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

public sealed class BrambleSovereignCopiesInAGameTests
{
    private const string Name = "Bramble Sovereign";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task TheCasterPaysAndTheEntrantsLastControllerGetsItsCopy(int seats)
    {
        using var game = Table(seats);
        await ScenarioKit.Cast(game, game.Alice, Name, "2GG");
        await game.ResolveAsync();
        Assert.Empty(game.Script(game.Alice).YesNoAsked);

        var entrant = (Permanent)await game.EnterAsync(game.Alice, "Grizzly Bears");
        var recipient = game.Players[^1];
        game.Services.Effects.Register(ControlEffects.Gain(entrant, recipient));
        ScenarioKit.Leave(game, entrant);
        var sovereign = Assert.Single(game.Alice.Zones.Battlefield.CardsView);
        ScenarioKit.Leave(game, sovereign);
        game.AddMana(game.Alice, "1G");
        game.Script(game.Alice).QueueYesNo(true);
        await game.ResolveAsync();

        Assert.Equal("Grizzly Bears", Assert.Single(Copies(recipient)).Name);
        Assert.Empty(game.Players.Where(player => player != recipient).SelectMany(Copies));
        Assert.Empty(game.Alice.ManaPool.Units);
    }

    /// <summary>CR 608.2h, 702.26b, 707.3: a Clone that phases out in response is copied as what it was a copy of.</summary>
    [Fact]
    public async Task AnEntrantThatPhasedOutAsACopyIsCopiedAsWhatItCopied()
    {
        using var game = Table(4);
        game.Place(game.Alice, Name);
        var angel = game.Place(game.Bob, "Serra Angel");
        var agent = new ScriptedAgent { PlainAnswers = true };
        game.SetAgent(game.Alice, agent);
        agent.QueueYesNo(true);
        agent.QueueFromPile(options => Assert.Single(options, option => option == angel));
        var clone = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        game.AddMana(game.Alice, "1G");
        await ScenarioKit.Cast(game, game.Bob, "Reality Ripple", "1U", clone);
        agent.QueueYesNo(true);
        await game.ResolveAsync();

        Assert.True(clone.IsPhasedOut);
        var copy = Assert.Single(Copies(game.Alice));
        Assert.Equal("Serra Angel", copy.Name);
        Assert.True(copy.HasEffectiveKeyword("Flying"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotPaysForItsOwnCopyAndPassesAnOpponents(bool clientBot)
    {
        using var game = Table(4);
        game.Place(game.Alice, Name);
        game.SetAgent(game.Alice, clientBot
            ? new BotPlayerAgent(game.Alice, new BotConfig("Burn", RandomSeed: 71, PrioritySearchEnabled: false))
            : new HeuristicBotAgent());
        game.AddMana(game.Alice, "1G");
        await game.EnterAsync(game.Bob, "Grizzly Bears");
        await game.ResolveAsync();
        Assert.Empty(Copies(game.Bob));

        await game.EnterAsync(game.Alice, "Serra Angel");
        await game.ResolveAsync();
        Assert.Equal("Serra Angel", Assert.Single(Copies(game.Alice)).Name);
    }

    private static IEnumerable<Permanent> Copies(Player player) =>
        player.Zones.Battlefield.CardsView.OfType<Permanent>().Where(permanent => permanent.IsToken);

    private static TestGame Table(int seats) => new(new TestSeat(Deck: ScenarioKit.Library), new TestSeat(Deck: ScenarioKit.Library),
        seats == 4 ? new TestSeat(Deck: ScenarioKit.Library) : null, dave: seats == 4 ? new TestSeat(Deck: ScenarioKit.Library) : null);
}
