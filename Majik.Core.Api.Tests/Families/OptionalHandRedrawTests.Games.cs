using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.CardText.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Definitions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Events;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Services;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
public sealed partial class OptionalHandRedrawTests
{
    private const string F = "line." + InstructionSpellFamily.FamilyName;
    private const string Row = OptionalHandRedrawSpellGame.Partition;
    private const string Seven = "Each player may discard their hand and draw seven cards";

    [Fact, ProvesFamily(F, Scenario.Baseline, Partition = Row)]
    public Task TheRowResolves() => ProofRunner.For(new InstructionSpellProof()).Baseline(
        new LineReading(InstructionSpellFamily.FamilyName, $"{Row};{Words.ToLowerInvariant()}"));

    [Fact, ProvesFamily(F, Scenario.ThreeSeats, Partition = Row)]
    public Task EveryoneChoosesBeforeTheFirstDiscard() => JeskaiMode_EmptyHandMayAcceptAndOnlyOptedInPlayersRedraw();

    [Fact, ProvesFamily(F, Scenario.ControlChange, Partition = Row)]
    public async Task ASpellOwnedByAnotherSeatStartsWithTheActivePlayer()
    {
        using var game = new TestGame(carol: new());
        var card = PlaceWheel(game, game.Bob, Seven);
        using (game.Game.EnterScope()) game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Exile, game.Bob);
        Majik.Core.Keywords.ExilePlayPermission.Grant(card, game.Alice,
            PermittedCastPrice.ItsManaCost);
        game.SetTurn(game.Bob);
        Stock(game, 8);
        foreach (var player in game.Players) game.Script(player).QueueYesNo(true);
        var draws = game.Record<CardDrawnEvent>();
        var offer = Majik.Core.Rules.PlayPermissions.Casts(game.Alice, game.Players, game.Bob, 1)
            .Single(way => way.Card == card);
        (await game.ActAsync(game.Alice, new PriorityAction.CastSpell(card, [],
            AlternativeCost: offer.Cost))).Should().BeTrue();
        await game.ResolveAsync();
        draws.Select(e => e.Player).Should().Equal(new[] { game.Bob, game.Carol!, game.Alice }.SelectMany(p => Enumerable.Repeat(p, 7)));
    }

    [Fact, ProvesFamily(F, Scenario.Copy, Partition = Row)]
    public async Task ASpellCopyAsksAgainAndSeatsMayChangeTheirAnswers()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        foreach (var (player, accept) in new[] { (game.Alice, true), (game.Bob, false), (game.Carol!, false) })
        {
            game.Script(player).QueueYesNo(accept);
            game.Script(player).QueueYesNo(!accept);
        }
        var draws = game.Record<CardDrawnEvent>();
        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        SpellCopier.PushCopyOfTopSpell(game.Services.Stack, game.Services.Stack.Top!, game.Carol!);
        await game.ResolveAsync();
        draws.Select(e => e.Player).Should().Equal(game.Players.SelectMany(p => Enumerable.Repeat(p, 5)));
    }

    [Fact, ProvesFamily(F, Scenario.LastKnownInformation, Partition = Row)]
    public async Task ACounteredWheelLeavesBothHandsUntouched()
    {
        using var game = new TestGame();
        Stock(game);
        var held = game.Place(game.Bob, "Grizzly Bears", ZoneType.Hand);
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        var counter = game.Place(game.Bob, "Counterspell", ZoneType.Hand);
        game.AddMana(game.Bob, "UU");
        (await game.CastAsync(game.Bob, counter, game.Services.Stack.Top!)).Should().BeTrue();
        await game.ResolveAsync();
        draws.Should().BeEmpty();
        discards.Should().BeEmpty();
        held.Zone.Should().Be(ZoneType.Hand);
    }

    [Fact, ProvesFamily(F, Scenario.Replacement, Partition = Row)]
    public async Task ReplacedDiscardsStillDraw()
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        game.Place(game.Bob, "Leyline of the Void");
        var held = game.Place(game.Alice, "Island", ZoneType.Hand);
        var madness = game.Place(game.Alice, "Fiery Temper", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false);
        game.Script(game.Carol!).QueueYesNo(true);
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();
        var resolved = game.Record<StackObjectResolvedEvent>();

        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        held.Zone.Should().Be(ZoneType.Exile);
        madness.Zone.Should().Be(ZoneType.Exile);
        resolved.Select(e => e.StackObject).OfType<ITriggeredAbility>().Should().ContainSingle(ability => ability.Source == madness);
        discards.Select(e => e.Player).Should().Equal(game.Alice, game.Alice);
        draws.Select(e => e.Player).Should().Equal(new[] { game.Alice, game.Carol! }.SelectMany(p => Enumerable.Repeat(p, 5)));
    }

    // CR 121.2b, 121.3, 608.2d: the draws are part of the option, so a player who can't make all of them can't take it.
    [Theory]
    [InlineData("Narset, Parter of Veils", true)]
    [InlineData("Spirit of the Labyrinth", false)]
    public async Task APlayerWhoCannotDrawFiveCardsIsNotOfferedTheRedraw(string limit, bool itsControllerMay)
    {
        using var game = new TestGame(carol: new());
        Stock(game);
        game.Place(game.Bob, limit);
        foreach (var player in game.Players)
        {
            game.Place(player, "Island", ZoneType.Hand);
            game.Script(player).QueueYesNo(true);
        }
        var draws = game.Record<CardDrawnEvent>();
        var discards = game.Record<DiscardedEvent>();

        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        discards.Select(e => e.Player).Should().Equal(itsControllerMay ? [game.Bob] : []);
        draws.Select(e => e.Player).Should().Equal(Enumerable.Repeat(game.Bob, itsControllerMay ? 5 : 0));
    }

    [Fact]
    public async Task ACardDiscardedToTheWheelCanReplaceTheFirstDraw()
    {
        using var game = new TestGame();
        Stock(game, 10);
        var imp = game.Place(game.Alice, "Stinkweed Imp", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false);
        var draws = game.Record<CardDrawnEvent>();

        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        imp.Zone.Should().Be(ZoneType.Hand);
        draws.Should().HaveCount(4).And.OnlyContain(e => e.Player == game.Alice);
        game.Alice.Zones.Library.Count.Should().Be(1);
    }

    [Fact]
    public async Task AShortLibraryLosesOnlyAfterTheOtherPlayersDraw()
    {
        using var game = new TestGame(carol: new());
        game.Place(game.Alice, "Mountain", ZoneType.Library);
        game.Place(game.Alice, "Island", ZoneType.Hand);
        for (var i = 0; i < 6; i++) game.Place(game.Carol!, "Plains", ZoneType.Library);
        game.Script(game.Alice).QueueYesNo(true);
        game.Script(game.Bob).QueueYesNo(false);
        game.Script(game.Carol!).QueueYesNo(true);
        var discards = game.Record<DiscardedEvent>();
        var draws = game.Record<CardDrawnEvent>();

        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        Assert.False(Assert.Single(discards).WasCost);
        draws.Select(e => e.Player).Should().Equal(new[] { game.Alice }.Concat(Enumerable.Repeat(game.Carol!, 5)));
        game.Alice.HasLost.Should().BeTrue();
    }

    [Theory]
    [InlineData("Plains", 9, 4, false)]
    [InlineData("Hill Giant", 9, 0, true)]
    [InlineData("Hill Giant", 6, 0, true)]
    [InlineData("Hill Giant", 5, 0, false)] // CR 704.5b: nothing would be left for its next draw step.
    public async Task TheBotWeighsItsHandAndLibrary(string held, int library, int lands, bool accepts)
    {
        using var game = new TestGame();
        for (var i = 0; i < library; i++) game.Place(game.Bob, "Mountain", ZoneType.Library);
        for (var i = 0; i < lands; i++) game.Place(game.Bob, "Mountain");
        if (lands > 0)
        {
            game.Place(game.Bob, "Dragon Fodder", ZoneType.Hand);
            game.Place(game.Bob, "Krenko's Command", ZoneType.Hand);
        }
        var old = game.Place(game.Bob, held, ZoneType.Hand);
        game.SetAgent(game.Bob, new Majik.Bot.BotPlayerAgent(game.Bob,
            new Majik.Bot.BotConfig("Default", PrioritySearchEnabled: false)));
        game.Script(game.Alice).QueueYesNo(false);
        var draws = game.Record<CardDrawnEvent>();

        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        draws.Should().HaveCount(accepts ? 5 : 0);
        old.Zone.Should().Be(accepts ? ZoneType.Graveyard : ZoneType.Hand);
        game.Bob.HasLost.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FourLargeHandsMoveInOneBatchBeforeAnyDraw(bool accept)
    {
        using var game = new TestGame(carol: new(), dave: new());
        Stock(game);
        foreach (var player in game.Players)
        {
            for (var i = 0; i < 30; i++) game.Place(player, "Mountain", ZoneType.Hand);
            game.Script(player).QueueYesNo(accept);
        }
        var discarded = game.Record<DiscardedEvent>();
        var draws = game.Record<CardDrawnEvent>();
        var batchSizeAtDraw = new List<int>();
        game.Services.EventBus.Subscribe<CardDrawnEvent>(_ => batchSizeAtDraw.Add(discarded.Count));

        (await game.CastAsync(game.Alice, PlaceWheel(game, game.Alice))).Should().BeTrue();
        await game.ResolveAsync();

        discarded.Should().HaveCount(accept ? 120 : 0);
        draws.Should().HaveCount(accept ? 20 : 0);
        if (accept)
        {
            var batch = discarded[0].Together;
            batch.Discards.Should().Equal(discarded);
            discarded.Should().OnlyContain(e => e.Together == batch);
            batchSizeAtDraw.Should().OnlyContain(size => size == 120);
        }
    }

    private static void Stock(TestGame game, int count = 6)
    {
        foreach (var player in game.Players)
            for (var i = 0; i < count; i++) game.Place(player, "Plains", ZoneType.Library);
    }

    private static Card PlaceWheel(TestGame game, Player owner, string words = Words) =>
        game.Place(owner, (Card)DefinitionBuild.Build(WheelDefinition(words), owner), ZoneType.Hand);

    private static CardDefinition WheelDefinition(string words = Words)
    {
        var host = EmbeddedCardRepository.Shared.GetByName("Will of the Jeskai")!;
        var read = OneLineSpell.Read(words, host);
        Assert.NotNull(read);
        var definition = words == Seven ? CardDefinition.Instant(Fixture, "{0}") : CardDefinition.Sorcery(Fixture, "{0}");
        return definition.WithSpell(read.Value.Spell).Build();
    }
}
