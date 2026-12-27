using Majik.Bot;
using Majik.Core.Api.Tests.DeckValidation;
using Majik.Core.Api.Tests.Families.SecondEffects;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Definitions;
using Majik.Core.Events;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Simulation;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "Guard")]
public sealed partial class CommanderChoiceRedrawInAGameTests
{
    internal const string Will = "Will of the Jeskai";
    private const string Commander = "Isamaru, Hound of Konda";
    internal const string Instant = "Revitalize";
    internal const string Tax = "Sphere of Resistance";
    private const string Mana = "CCCR";

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    [Validates(Will, 1, 1, 2)]
    [SecondEffectCase]
    public Task AStolenCommanderAllowsBothModes_AndDiscardedSpellsGetFlashback(int seats) => Play(seats);

    internal static async Task Play(int seats)
    {
        var card = EmbeddedCardRepository.Shared.GetByName(Will)!;
        var line = Assert.Single(PrintedLines.Of(card), printed => printed.IsModal);
        var family = new CommanderChoiceSpellFamily();
        var read = Assert.IsType<LineReading>(family.Read(card, line));
        Assert.IsType<EffectDef.Modal>(family.DefineSpell(read)?.Effect);

        using var game = NewGame(seats);
        var commander = (Permanent)Assert.Single(game.CommandersOf(game.Bob));
        game.Place(game.Bob, commander);
        Table.Of(game).TakeNow(commander);
        game.Place(game.Bob, Tax);
        var instant = game.Place(game.Alice, Instant, ZoneType.Hand);
        var sorcery = game.Place(game.Alice, "Divination", ZoneType.Hand);
        var otherInstant = game.Place(game.Bob, Instant, ZoneType.Hand);
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana + "C");
        game.Script(game.Alice).QueueModes(1, 0);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false); // Leave Bob's commander in exile.
        game.Script(game.Bob).QueueYesNo(true);
        foreach (var other in game.Players.Skip(2)) game.Script(other).QueueYesNo(false);
        var draws = game.Record<CardDrawnEvent>();

        Assert.True(await game.CastAsync(game.Alice, spell));
        game.Leave(commander, ZoneType.Exile);
        await game.ResolveAsync();

        Assert.Equal(ZoneType.Graveyard, instant.Zone);
        Assert.Equal(ZoneType.Graveyard, sorcery.Zone);
        Assert.Equal(ZoneType.Graveyard, otherInstant.Zone);
        Assert.Equal(Enumerable.Repeat(game.Alice, 5).Concat(Enumerable.Repeat(game.Bob, 5)),
            draws.Select(draw => draw.Player));
        game.AddMana(game.Alice, "CW");
        Assert.Empty(GroupFlashbackInAGameTests.Offers(game, game.Alice, instant));
        game.AddMana(game.Alice, "C");
        var flashback = Assert.Single(GroupFlashbackInAGameTests.Offers(game, game.Alice, instant));
        Assert.True(await game.ActAsync(game.Alice, flashback));
        await game.ResolveAsync();
        Assert.Equal(ZoneType.Exile, instant.Zone);
        game.AddMana(game.Alice, "CCCUR");
        Assert.Single(GroupFlashbackInAGameTests.Offers(game, game.Alice, sorcery));
        Assert.Empty(GroupFlashbackInAGameTests.Offers(game, game.Alice, spell));
        game.SetTurn(game.Bob);
        game.AddMana(game.Bob, "CCW");
        Assert.Empty(GroupFlashbackInAGameTests.Offers(game, game.Bob, otherInstant));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task WithoutACommanderOnlyOneModeHappens(int mode)
    {
        using var game = NewGame(2);
        var instant = game.Place(game.Alice, Instant, ZoneType.Graveyard);
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        game.Script(game.Alice).QueueMode(mode);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false);

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.Equal(mode == 0 ? 5 : 0, game.Alice.Zones.Hand.Count);
        game.AddMana(game.Alice, "CW");
        Assert.Equal(mode == 1 ? 1 : 0, GroupFlashbackInAGameTests.Offers(game, game.Alice, instant).Count());
    }

    [Fact]
    public async Task SacrificingTheCommanderToPayKeepsBothModes()
    {
        using var game = NewGame(2);
        var commander = (Permanent)Assert.Single(game.CommandersOf(game.Alice));
        game.Place(game.Alice, commander);
        var altar = game.Place(game.Alice, "Phyrexian Altar");
        var instant = game.Place(game.Alice, Instant, ZoneType.Hand);
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, "CCR");
        game.Script(game.Alice).QueueModes(0, 1);
        game.Script(game.Alice).QueueManaFrom(altar);
        game.Script(game.Alice).QueueYesNo(false); // Leave the commander in the graveyard.
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false);

        Assert.True(await game.CastAsync(game.Alice, spell));
        Assert.Equal(ZoneType.Graveyard, commander.Zone);
        await game.ResolveAsync();

        Assert.Equal(5, game.Alice.Zones.Hand.Count);
        game.AddMana(game.Alice, "CW");
        Assert.Single(GroupFlashbackInAGameTests.Offers(game, game.Alice, instant));
    }

    [Fact]
    public async Task ACopyKeepsBothModesAndAsksForFreshChoices()
    {
        using var game = NewGame(4);
        var commander = (Permanent)Assert.Single(game.CommandersOf(game.Alice));
        game.Place(game.Alice, commander);
        var aliceInstant = game.Place(game.Alice, Instant, ZoneType.Hand);
        var bobInstant = game.Place(game.Bob, Instant, ZoneType.Hand);
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        game.Script(game.Alice).QueueModes(0, 1);
        Assert.True(await game.CastAsync(game.Alice, spell));
        game.Script(game.Alice).QueueYesNo(false); // Leave the commander in exile.
        game.Leave(commander, ZoneType.Exile);

        var copier = game.Place(game.Bob, "Reverberate", ZoneType.Hand);
        game.AddMana(game.Bob, "RR");
        Assert.True(await game.CastAsync(game.Bob, copier, game.Services.Stack.Top!));
        game.Script(game.Alice).QueueYesNo(false);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false);
        foreach (var other in game.Players.Skip(2))
        {
            game.Script(other).QueueYesNo(false);
            game.Script(other).QueueYesNo(false);
        }
        await game.ResolveAsync();

        foreach (var (player, instant) in new[] { (game.Alice, aliceInstant), (game.Bob, bobInstant) })
        {
            Assert.Equal(5, player.Zones.Hand.Count);
            Assert.Equal(ZoneType.Graveyard, instant.Zone);
            game.AddMana(player, "CW");
            Assert.Single(GroupFlashbackInAGameTests.Offers(game, player, instant));
        }
    }

    [Fact]
    public async Task AStackForkCanMakeADifferentRedrawChoice()
    {
        using var game = NewGame(4);
        game.Place(game.Alice, (Permanent)Assert.Single(game.CommandersOf(game.Alice)));
        var instant = game.Place(game.Alice, Instant, ZoneType.Hand);
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana);
        game.Script(game.Alice).QueueModes(1, 0);
        game.Script(game.Alice).QueueYesNo(true);
        foreach (var other in game.Players.Skip(1)) game.Script(other).QueueYesNo(false);
        Assert.True(await game.CastAsync(game.Alice, spell));

        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ =>
        {
            var script = new ScriptedAgent { PlainAnswers = true };
            script.QueueYesNo(false);
            return script;
        }, game.Services.Stack, game.Services.TurnState, game.Services.Cards);
        Assert.True(fork.State.IsComplete);
        using (fork.UncheckedDriver.Open()) await fork.UncheckedDriver.PriorityRoundAsync();

        var alice = fork.State.PlayerFor(game.Alice);
        Assert.Equal(Instant, Assert.Single(alice.Zones.Hand.CardsView).Name);
        Assert.Equal(ZoneType.Hand, instant.Zone);
        await game.ResolveAsync();
        game.AddMana(game.Alice, "CW");
        Assert.Equal(5, game.Alice.Zones.Hand.Count);
        Assert.Single(GroupFlashbackInAGameTests.Offers(game, game.Alice, instant));
        Assert.Equal(Instant, Assert.Single(alice.Zones.Hand.CardsView).Name);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BotsChooseRedrawAndFlashbackForTheirOwnDiscard(bool heuristic)
    {
        using var game = NewGame(2);
        game.Place(game.Alice, (Permanent)Assert.Single(game.CommandersOf(game.Alice)));
        var instant = Assert.IsAssignableFrom<Card>(game.Place(game.Alice, Instant, ZoneType.Hand));
        var spell = game.Place(game.Alice, Will, ZoneType.Hand);
        game.AddMana(game.Alice, Mana + "CW");
        game.SetAgent(game.Alice, heuristic
            ? new HeuristicBotAgent()
            : new BotPlayerAgent(game.Alice, new BotConfig("Default", PrioritySearchEnabled: false)));
        game.Script(game.Bob).QueueYesNo(false);
        var draws = game.Record<CardDrawnEvent>();

        Assert.True(await game.CastAsync(game.Alice, spell));
        await game.ResolveAsync();

        Assert.True(draws.Count(draw => draw.Player == game.Alice) >= 5);
        Assert.True(instant.Zone == ZoneType.Exile || instant.RuntimeFlashbackChargesItsManaCost);
    }

    internal static TestGame NewGame(int seats) => Table.New(deck: Enumerable.Repeat("Plains", 30).ToArray(),
        atLeast: seats, commanders: [[Commander], [Commander], [Commander], [Commander]]);
}
