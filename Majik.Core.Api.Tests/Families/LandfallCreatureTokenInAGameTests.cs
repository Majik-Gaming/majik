using System.Text.RegularExpressions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Definitions;
using Majik.Core.Players;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>Project 350769385: "Landfall — Whenever a land you control enters, create [creature tokens]." (CR 603.6a, 603.2c, 111.3).</summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class LandfallCreatureTokenInAGameTests
{
    private const string TriggerFamily = "line." + TriggeredLineFamily.FamilyName;
    private const string Partition = LandfallCreatureTokenPartition.Name;
    private const string Sporemound = "Sporemound";
    private const string Ress = "M'Ress, Crew Coordinator";
    private const string Giant = "Elfsworn Giant";

    [Fact]
    public async Task APlayedLandAndALandPutOntoTheBattlefieldEachMakeOneSaproling()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        game.Place(game.Alice, Sporemound);
        var land = game.Place(game.Alice, "Forest", ZoneType.Hand);
        Assert.True(await game.ActAsync(game.Alice, new Majik.Core.Players.Agents.PriorityAction.PlayLand(land)));
        await game.ResolveAsync();
        game.Enter(game.Alice, "Swamp");
        await game.ResolveAsync();

        Assert.Equal(2, Tokens(game.Alice).Count());
        Assert.All(Tokens(game.Alice), token => AssertToken(token, "Saproling Token", 1, 1, ManaColor.Green, CardSubtype.Saproling));
    }

    // CR 603.2c.
    [Fact]
    public async Task TwoLandsThatEnterTogetherGiveTwoTriggers()
    {
        using var game = new TestGame();
        game.Place(game.Alice, Sporemound);
        Together(game, (game.Place(game.Alice, "Forest", ZoneType.Hand), game.Alice),
            (game.Place(game.Alice, "Mountain", ZoneType.Hand), game.Alice));
        await game.ResolveAsync();
        Assert.Equal(2, Tokens(game.Alice).Count());
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task AnotherPlayersLandAndANonlandMakeNothing(int seats)
    {
        using var game = seats == 2 ? new TestGame() : new TestGame(carol: new(), dave: new());
        game.Place(game.Alice, Sporemound);
        foreach (var other in game.Players.Skip(1)) game.Enter(other, "Forest");
        game.Enter(game.Alice, "Grizzly Bears");
        await game.ResolveAsync();
        foreach (var seat in game.Players) Assert.Empty(Tokens(seat));
    }

    // CR 603.6a.
    [Fact]
    public async Task TheSourceAndALandThatEnterTogetherStillTrigger()
    {
        using var game = new TestGame();
        Together(game, (game.Place(game.Alice, Sporemound, ZoneType.Hand), game.Alice),
            (game.Place(game.Alice, "Forest", ZoneType.Hand), game.Alice));
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice));
    }

    // CR 603.3a, 109.5.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ControlChange, Partition = Partition)]
    public async Task OnlyTheNewControllersLandsCountAfterTheSourceChangesHands()
    {
        using var game = new TestGame(carol: new());
        var mound = (Permanent)game.Place(game.Alice, Sporemound);
        mound.ChangeController(game.Carol);
        game.Enter(game.Alice, "Forest");
        game.Enter(game.Bob, "Swamp");
        await game.ResolveAsync();
        foreach (var seat in game.Players) Assert.Empty(Tokens(seat));

        game.Enter(game.Carol, "Mountain");
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Carol));
        Assert.Empty(Tokens(game.Alice));
    }

    // CR 113.7a.
    [Theory]
    [InlineData(ZoneType.Exile)]
    [InlineData(ZoneType.Graveyard)]
    [InlineData(ZoneType.Hand)]
    [ProvesFamily(TriggerFamily, Scenario.LastKnownInformation, Partition = Partition)]
    public async Task ASourceThatLeftStillLeavesItsToken(ZoneType to)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        var mound = (Permanent)game.Place(game.Alice, Sporemound);
        game.Enter(game.Alice, "Forest");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.False(game.Services.Stack.IsEmpty);
        game.Leave(mound, to);
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Alice));
    }

    // CR 614.1a, 111.4.
    [Theory]
    [InlineData(Ress, 2, "Officer Token", 1, 1, ManaColor.Red, new[] { CardSubtype.Officer })]
    [InlineData(Giant, 1, "Elf Warrior Token", 1, 1, ManaColor.Green, new[] { CardSubtype.Elf, CardSubtype.Warrior })]
    [ProvesFamily(TriggerFamily, Scenario.Replacement, Partition = Partition)]
    public async Task ADoublerDoublesTheTwoTokenAndTheTwoSubtypeForms(string card, int count, string name, int power,
        int toughness, ManaColor color, CardSubtype[] subtypes)
    {
        using var game = new TestGame();
        await ScenarioKit.PutReplacement(game, game.Alice, "Doubling Season");
        game.Place(game.Alice, card);
        game.Enter(game.Alice, "Forest");
        await game.ResolveAsync();
        var tokens = Tokens(game.Alice).ToArray();
        Assert.Equal(count * 2, tokens.Length);
        Assert.All(tokens, token => AssertToken(token, name, power, toughness, color, subtypes));
    }

    // CR 707.2: a copy of the source has a trigger of its own.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.Copy, Partition = Partition)]
    public async Task ACopyOfTheSourceHasItsOwnTrigger()
    {
        using var game = new TestGame();
        var mound = (Permanent)game.Place(game.Alice, Sporemound);
        Assert.Single(Majik.Core.Tokens.TokenFactory.CreateCopies(mound, game.Bob, zones: game.Services.Zones));
        game.Enter(game.Bob, "Forest");
        await game.ResolveAsync();
        Assert.Single(Tokens(game.Bob), t => t.Name == "Saproling Token");
        Assert.DoesNotContain(Tokens(game.Alice), t => t.Name == "Saproling Token");
    }

    // CR 800.4a.
    [Fact]
    [ProvesFamily(TriggerFamily, Scenario.ThreeSeats, Partition = Partition)]
    public async Task AConcessionRemovesTheWaitingAbilityAndMakesNoToken()
    {
        using var game = new TestGame(carol: new());
        game.SetTurn(game.Alice);
        game.Place(game.Carol, Sporemound);
        game.Enter(game.Carol, "Forest");
        game.Services.Triggers.PutPendingTriggersOnStack(game.Alice);
        Assert.False(game.Services.Stack.IsEmpty);
        _ = game.Game.ConcedeWhenNextChecked(game.Carol);
        game.CheckStateBasedActions();
        await game.ResolveAsync();
        Assert.True(game.Carol.HasLost);
        foreach (var seat in game.Players) Assert.Empty(Tokens(seat));
    }

    // A fork carries the waiting trigger.
    [Fact]
    public async Task AForkCarriesTheWaitingTrigger()
    {
        using var live = new TestGame(carol: new());
        live.SetTurn(live.Alice);
        live.Place(live.Alice, Sporemound);
        live.Enter(live.Alice, "Forest");
        var fork = Majik.Core.Simulation.SandboxGame.From(live.Players, new Majik.Core.Random.GameRandom(17),
            _ => new Majik.Core.Players.Agents.ScriptedAgent { PlainAnswers = true }, live.Services.Stack,
            live.Services.TurnState, EmbeddedCardRepository.Shared);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();
        Assert.Single(Tokens(fork.Game.Players[0]));
        Assert.Empty(Tokens(live.Alice));
    }

    // Stay unread: two colours, colourless artifact, a second sentence, a subtype pair that is one type.
    [Theory]
    [InlineData("a 2/2 red and green Worm creature token")]
    [InlineData("a 2/2 colorless Robot artifact creature token")]
    [InlineData("a 1/1 green Insect creature token. Draw a card at random")]
    [InlineData("a 1/1 green Time Lord creature token")]
    [InlineData("a 1/1 green Elf Elf creature token")]
    [InlineData("a 1/1 green Elf Warrior Soldier creature token")]
    [InlineData("a 3/4 green Treefolk creature token with reach")]
    [InlineData("a 1/1 green Saproling creature token with first strike")]
    public void EveryOtherLandfallTokenIsNotProved(string tokens)
    {
        var card = new CardEntity { Name = "Probe", TypeLine = "Creature", OracleText = $"Landfall — Whenever a land you control enters, create {tokens}." };
        Assert.Null(new TriggeredLineFamily().Read(card, card.OracleText));
    }

    [Theory]
    [InlineData(Sporemound)]
    [InlineData(Ress)]
    [InlineData(Giant)]
    [InlineData("Zendikar's Roil")]
    [InlineData("Dancing from Dark to Dawn")]
    [InlineData("Greensleeves, Maro-Sorcerer")]
    [InlineData("Thranduil the Strategist")]
    [InlineData("Shuttlecraft Galileo")]
    [InlineData("Maja, Bretagard Protector")]
    [InlineData("Dragonback Assault")]
    [InlineData("Rampaging Baloths")]
    public void EveryListedLandfallLineIsRead(string name)
    {
        var row = EmbeddedCardRepository.Shared.GetByName(name)!;
        var line = row.OracleText!.Split('\n').Single(l => l.StartsWith("Landfall", StringComparison.Ordinal));
        var reading = new TriggeredLineFamily().Read(row, line);
        Assert.NotNull(reading);
        Assert.StartsWith(Partition, reading.Parameters, StringComparison.Ordinal);
    }

    private static IEnumerable<Permanent> Tokens(Player seat) =>
        seat.Zones.Battlefield.CardsView.OfType<Permanent>().Where(card => card.IsToken);

    private static void Together(TestGame game, params (ICard Card, Player Controller)[] entering)
    {
        using var scope = game.Game.EnterScope();
        game.Services.Zones.MoveCardsTo([.. entering.Select(e =>
            new Majik.Core.Services.ZoneMove(e.Card, ZoneType.Battlefield, e.Controller))]);
    }

    private static void AssertToken(Permanent token, string name, int power, int toughness, ManaColor color,
        params CardSubtype[] subtypes)
    {
        Assert.Equal(name, token.Name);
        Assert.Equal((power, toughness), (token.GetEffectivePower(), token.GetEffectiveToughness()));
        Assert.Equal([color], token.GetEffectiveColors());
        Assert.Equal(subtypes.Order(), token.GetEffectiveSubtypes().Order());
    }
}
