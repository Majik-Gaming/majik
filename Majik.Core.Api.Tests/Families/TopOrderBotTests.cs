using Majik.Bot;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>What both bots pick from the top of a library: an opponent loses what helps them most, the bot keeps what helps
/// it most, and it does not pay to look at the same cards twice.</summary>
[OwnCardRows("which card both bots pick, and that they do not look twice")]
public sealed class TopOrderBotTests
{
    private static readonly string[] Top = ["Shock", "Forest", "Craw Wurm", "Island", "Plains"];

    private static TestGame Table(int lands)
    {
        var game = new TestGame(new TestSeat(Deck: [.. Top, "Swamp"]), new TestSeat(Deck: [.. Top, "Swamp"]),
            carol: new(Deck: [.. Top, "Swamp"]), dave: new(Deck: [.. Top, "Swamp"]));
        foreach (var seat in game.Players)
            for (var i = 0; i < lands; i++) game.Place(seat, i % 2 == 0 ? "Forest" : "Mountain");
        return game;
    }

    private static void Seat(TestGame game, bool shipped)
    {
        foreach (var seat in game.Players)
            game.SetAgent(seat, Bot(seat, shipped));
    }

    private static IPlayerAgent Bot(Player player, bool shipped) =>
        shipped ? BotSeat.Create(player, "Default", 41, "heuristic") : new HeuristicBotAgent();

    // An opponent short of lands needs one. With four lands it wants a spell, and a "may" leaves a land on top.
    public static TheoryData<string, string, int, string?, bool> Takes()
    {
        var cases = new TheoryData<string, string, int, string?, bool>();
        foreach (var shipped in new[] { false, true })
        foreach (var (name, mana, lands, lost) in new (string, string, int, string?)[]
                 {
                     ("Wu Spy", "UU", 1, "Forest"), ("Wu Spy", "UU", 4, "Shock"),
                     ("Cruel Fate", "UUUUU", 1, "Forest"), ("Cruel Fate", "UUUUU", 4, "Craw Wurm"),
                     ("Eye Spy", "U", 1, null), ("Eye Spy", "U", 4, "Shock"),
                     ("Draugr Thought-Thief", "UUU", 1, null), ("Draugr Thought-Thief", "UUU", 4, "Shock"),
                 })
            cases.Add(name, mana, lands, lost, shipped);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Takes))]
    public async Task AnOpponentLosesTheCardThatHelpsThemMost(string name, string mana, int lands, string? lost, bool shipped)
    {
        using var game = Table(lands);
        if (name is "Cruel Fate" or "Eye Spy") await ScenarioKit.Cast(game, game.Alice, name, mana, game.Bob);
        else await ScenarioKit.Cast(game, game.Alice, name, mana);
        Seat(game, shipped);
        await game.ResolveAsync();

        Assert.Equal(lost is null ? [] : [lost],
            game.Players.Skip(1).SelectMany(seat => seat.Zones.Graveyard.CardsView).Select(card => card.Name));
        Assert.Equal(Top.Append("Swamp"), game.Alice.Zones.Library.CardsView.Select(card => card.Name));
    }

    [Theory]
    [InlineData(1, false, "Forest")]
    [InlineData(1, true, "Forest")]
    [InlineData(4, false, "Shock")]
    [InlineData(4, true, "Shock")]
    public async Task TheBotKeepsItsOwnBestCard(int lands, bool shipped, string kept)
    {
        using var game = Table(lands);
        await ScenarioKit.Cast(game, game.Alice, "Gurmag Nightwatch", "UGB");
        Seat(game, shipped);
        await game.ResolveAsync();

        Assert.Equal(kept, game.Alice.Zones.Library.CardsView[0].Name);
        Assert.Equal(2, game.Alice.Zones.Graveyard.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ALandInHandCountsTowardsTheLandsStillNeeded(bool landInHand, bool shipped)
    {
        using var game = Table(1);
        if (landInHand) game.Place(game.Alice, "Island", ZoneType.Hand);
        await ScenarioKit.Cast(game, game.Alice, "Sage Owl", "UU");
        Seat(game, shipped);
        await game.ResolveAsync();

        Assert.Equal(landInHand ? ["Forest", "Shock", "Craw Wurm", "Island"] : ["Forest", "Island", "Shock", "Craw Wurm"],
            game.Alice.Zones.Library.CardsView.Take(4).Select(card => card.Name));
    }

    [Theory]
    [InlineData("Rootwater Mystic", "UU", false)]
    [InlineData("Rootwater Mystic", "UU", true)]
    [InlineData("Elemental Augury", "UUU", false)]
    [InlineData("Elemental Augury", "UUU", true)]
    public async Task TheBotNeverPaysToSeeTheSameCardsAgain(string name, string mana, bool shipped)
    {
        using var game = Table(4);
        game.Place(game.Alice, name);
        var looks = game.Record<CardRevealedEvent>();
        Seat(game, shipped);
        game.SetTurn(game.Players[^1], StepStateType.End, 3);
        var acts = 0;
        for (; acts < 8; acts++)
        {
            game.AddMana(game.Alice, mana);
            var agent = Bot(game.Alice, shipped);
            var action = await agent.ChoosePriorityActionAsync(game.Context(game.Alice));
            if (action is not PriorityAction.ActivateAbility) break;
            Assert.True(await game.ActAsync(game.Alice, action));
            await game.ResolveAsync();
        }

        Assert.InRange(acts, 1, game.Players.Count);
        Assert.Distinct(looks.Select(look => look.Card));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TheBotKeepsItsCreaturesWhenAWitchOffersToExileACard(bool shipped)
    {
        using var game = Table(4);
        game.Place(game.Alice, "Thoughtpicker Witch");
        game.Place(game.Alice, "Grizzly Bears");
        game.AddMana(game.Alice, "B");
        Seat(game, shipped);
        foreach (var (active, step) in new[] { (game.Alice, StepStateType.PreCombatMain), (game.Players[^1], StepStateType.End) })
        {
            game.SetTurn(active, step, 3);
            var agent = Bot(game.Alice, shipped);
            Assert.IsNotType<PriorityAction.ActivateAbility>(await agent.ChoosePriorityActionAsync(game.Context(game.Alice)));
        }
    }
}
