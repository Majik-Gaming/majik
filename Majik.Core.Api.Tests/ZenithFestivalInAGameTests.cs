using FluentAssertions;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.Families;
using Majik.Core.Cards;
using Majik.Core.Costs;
using Majik.Core.Game;
using Majik.Core.Keywords;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.StateMachine;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;
using Spell = Majik.Core.Spells.Spell;

namespace Majik.Core.Api.Tests;

/// <summary>
/// Zenith Festival in real games: the announced X (CR 107.3a) cast from hand and for its harmonize cost
/// (CR 702.180a-b), the tapped creature's power taking generic mana and never X (CR 601.2f), the permission over the
/// exiled cards (CR 514.2, 611.2a, 305.2), the copy (CR 707.10a) and the exile of the spell on every exit.
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("Announced X, creature payments for harmonize, and the spell's destination after different stack exits.")]
public sealed class ZenithFestivalInAGameTests
{
    private const string Festival = "Zenith Festival";
    private static readonly ManaCost HarmonizeCost = ManaCost.Parse("{X}{R}{R}");

    private static PriorityAction.CastSpell Harmonize(ICard card) =>
        new(card, [], AlternativeCost: new HarmonizeAlternativeCost(HarmonizeCost));

    private static TestGame Seats(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new TestSeat()),
        _ => new TestGame(carol: new TestSeat(), dave: new TestSeat()),
    };

    private static List<ICard> Library(Player player) => [.. player.Zones.Library.GetCards()];

    private static void Stock(TestGame game, Player player, params string[] names)
    {
        foreach (var name in names) game.Place(player, name, ZoneType.Library);
    }

    private static Card Put(TestGame game, ZoneType zone, Player? caster = null) =>
        (Card)game.Place(caster ?? game.Alice, Festival, zone);

    private static Permanent Creature(TestGame game, string name, Player? controller = null) =>
        (Permanent)game.Place(controller ?? game.Alice, name);

    private static bool Holds(Player player, ICard card) =>
        card is Card concrete && ReferenceEquals(concrete.RuntimeExileCastAllowedCaster, player)
        || card is Permanent land && ReferenceEquals(land.RuntimeExileLandPlayAllowedPlayer, player);

    /// <summary>Alice casts from hand with X, at <c>X + 2</c> red mana.</summary>
    private static async Task CastFromHand(TestGame game, ICard card, int x)
    {
        game.AddMana(game.Alice, $"{{{x}}}{{R}}{{R}}");
        game.Script(game.Alice).QueueX(x);
        (await game.CastAsync(game.Alice, card)).Should().BeTrue();
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task FromHandThenFromTheGraveyard_ExilesXCards_ThenItself(int seats)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        Stock(game, game.Alice, "Forest", "Mountain", "Grizzly Bears", "Hill Giant", "Island", "Swamp");
        var library = Library(game.Alice);
        var card = Put(game, ZoneType.Hand);

        await CastFromHand(game, card, 2);
        await game.ResolveAsync();

        library.Take(2).Should().OnlyContain(c => c.Zone == ZoneType.Exile && Holds(game.Alice, c));
        card.Zone.Should().Be(ZoneType.Graveyard);
        Library(game.Alice).Should().Equal(library.Skip(2));

        var payer = Creature(game, "Serra Angel"); // power 4
        game.AddMana(game.Alice, "{R}{R}");
        game.Script(game.Alice).QueueChoice(options => options);
        game.Script(game.Alice).QueueX(3);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        payer.IsTapped.Should().BeTrue("the creature is tapped as a cost (CR 702.180b)");
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("{3}{R}{R} less 4 is {R}{R}");
        game.Services.Stack.GetAll().OfType<Spell>().Single().ChosenX.Should().Be(3, "the creature reduces mana, not X");
        await game.ResolveAsync();

        library.Skip(2).Take(3).Should().OnlyContain(c => c.Zone == ZoneType.Exile && Holds(game.Alice, c));
        Library(game.Alice).Should().Equal(library.Skip(5));
        card.Zone.Should().Be(ZoneType.Exile, "a harmonized spell is exiled as it leaves the stack (CR 702.180a)");
        Holds(game.Alice, card).Should().BeFalse("the spell is not among the cards it exiled");
        game.Players.Skip(1).Should().OnlyContain(p => p.Zones.Exile.GetCards().Count() == 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task XOfZero_ExilesNothing_AndTheSpellStillLeaves(bool harmonized)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Stock(game, game.Alice, "Forest", "Mountain");
        var library = Library(game.Alice);
        var card = Put(game, harmonized ? ZoneType.Graveyard : ZoneType.Hand);
        var giant = Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{R}{R}");
        game.Script(game.Alice).QueueX(0);
        if (harmonized) game.Script(game.Alice).QueueChoice(options => options);

        (await game.ActAsync(game.Alice, harmonized ? Harmonize(card) : new PriorityAction.CastSpell(card, [])))
            .Should().BeTrue();
        await game.ResolveAsync();

        Library(game.Alice).Should().Equal(library);
        card.Zone.Should().Be(harmonized ? ZoneType.Exile : ZoneType.Graveyard);
        giant.IsTapped.Should().Be(harmonized);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public async Task AShortOrEmptyLibrary_IsExiledWhole_AndNobodyLoses(int cards)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < cards; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var card = Put(game, ZoneType.Hand);

        await CastFromHand(game, card, 5);
        await game.ResolveAsync();

        game.Alice.Zones.Library.GetCards().Should().BeEmpty();
        game.Alice.Zones.Exile.GetCards().Count().Should().Be(cards);
        game.Alice.HasLost.Should().BeFalse("only a draw from an empty library loses (CR 704.5b)");
        game.Game.Departures.Should().BeEmpty();
    }

    /// <summary>CR 514.2, 611.2a: through the opponents' turns and your next turn, and to its cleanup, at two, three and
    /// four seats; only the caster may use it.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    public async Task ThePermission_LastsUntilTheEndOfYourNextTurn(int seats, bool harmonized)
    {
        using var game = Seats(seats);
        game.SetTurn(game.Alice);
        var deck = Enumerable.Repeat("Island", 20).ToArray();
        foreach (var player in game.Players) Stock(game, player, deck);
        var card = Put(game, harmonized ? ZoneType.Graveyard : ZoneType.Hand);
        if (harmonized)
        {
            Creature(game, "Hill Giant");
            game.AddMana(game.Alice, "{R}{R}");
            game.Script(game.Alice).QueueX(3);
            game.Script(game.Alice).QueueChoice(options => options);
            (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        }
        else await CastFromHand(game, card, 3);
        var top = Library(game.Alice).Take(3).ToList();
        await game.ResolveAsync();

        top.Should().OnlyContain(c => Holds(game.Alice, c));
        await game.BeginStepAsync(StepStateType.Cleanup);
        top.Should().OnlyContain(c => Holds(game.Alice, c), "this turn is not your next turn");

        var turn = 2;
        foreach (var opponent in game.Players.Skip(1))
        {
            await game.RunTurnAsync(opponent, turn++);
            top.Should().OnlyContain(c => Holds(game.Alice, c), $"{opponent.Name}'s turn is not yours");
            game.Players.Where(p => !ReferenceEquals(p, game.Alice))
                .Should().OnlyContain(p => top.All(c => !Holds(p, c)), "the permission is the caster's (CR 109.5)");
        }

        game.SetTurn(game.Alice, turn: turn);
        await game.BeginStepAsync(StepStateType.End);
        top.Should().OnlyContain(c => Holds(game.Alice, c), "the end step of your next turn is still in it");
        await game.BeginStepAsync(StepStateType.Cleanup);

        top.Should().NotContain(c => Holds(game.Alice, c), "it ended at the cleanup of your next turn");
        top.Should().OnlyContain(c => c.Zone == ZoneType.Exile, "the cards stay exiled");
    }

    /// <summary>CR 305.2, 601.2: a land among the cards uses the land drop, this turn and the next; a spell is paid for.</summary>
    [Fact]
    public async Task LandsAmongTheCards_UseTheLandDrop_AndTheSpellsCostTheirMana()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Stock(game, game.Alice, "Forest", "Mountain", "Grizzly Bears", "Island", "Island");
        var library = Library(game.Alice);
        var card = Put(game, ZoneType.Hand);
        await CastFromHand(game, card, 3);
        await game.ResolveAsync();
        var (forest, mountain, bears) = ((Card)library[0], (Card)library[1], (Card)library[2]);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(forest))).Should().BeTrue();
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(mountain))).Should()
            .BeFalse("one land each turn (CR 305.2)");
        var cast = new PriorityAction.CastSpell(bears, [],
            AlternativeCost: new ExileCastAlternativeCost("from exile", bears.RuntimeExileCastCost!));
        (await game.ActAsync(game.Alice, cast)).Should().BeFalse("its mana is still to be paid");
        game.AddMana(game.Alice, "{G}{1}");
        (await game.ActAsync(game.Alice, cast)).Should().BeTrue();
        await game.ResolveAsync();
        bears.Zone.Should().Be(ZoneType.Battlefield);

        Stock(game, game.Bob, "Island", "Island");
        await game.RunTurnAsync(game.Bob, turn: 2);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ => new PriorityAction.PlayLand(mountain));
        await game.RunTurnAsync(game.Alice, turn: 3);
        mountain.Zone.Should().Be(ZoneType.Battlefield, "it may still be played in your next turn");
    }

    /// <summary>CR 709.4b, 716.3d, 611.2a: each face of a card with several is offered from exile at its own price, and
    /// none once the permission has ended.</summary>
    [Fact]
    public async Task CardsWithSeveralFaces_OfferEachFace_WhileThePermissionLasts()
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Stock(game, game.Alice, "Bonecrusher Giant", "Wear // Tear", "Island", "Island");
        Stock(game, game.Bob, "Island", "Island");
        game.Place(game.Bob, "Mind Stone");
        game.Place(game.Bob, "Glorious Anthem");
        var exiled = Library(game.Alice).Take(2).ToList();
        var card = Put(game, ZoneType.Hand);
        await CastFromHand(game, card, 2);
        await game.ResolveAsync();

        string[] Ways(ICard face)
        {
            game.AddMana(game.Alice, "{R}{R}{W}{W}");
            return [.. (KeywordLines.Offer(game, game.Alice).CastOptions ?? [])
                .Where(o => o.CardInstanceId == face.InstanceId).Select(o => o.Id)];
        }

        Ways(exiled[0]).Should().BeEquivalentTo("exile", "exile-adventure");
        Ways(exiled[1]).Should().BeEquivalentTo("exile-split-left", "exile-split-right");

        await game.RunTurnAsync(game.Bob, turn: 2);
        game.SetTurn(game.Alice, turn: 3);
        Ways(exiled[0]).Should().BeEquivalentTo("exile", "exile-adventure");
        await game.BeginStepAsync(StepStateType.Cleanup);
        game.SetTurn(game.Alice, turn: 5);

        foreach (var face in exiled) Ways(face).Should().BeEmpty();
    }

    /// <summary>CR 707.10, 707.10a: the copy of the harmonized spell has its X, exiles its controller's own cards and
    /// ceases to exist; the card is exiled.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ACopyOfTheHarmonizedSpell_KeepsX_AndCeasesToExist(bool opponentCopies)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        foreach (var player in game.Players) Stock(game, player, "Forest", "Mountain", "Island", "Swamp", "Plains", "Forest", "Forest", "Forest");
        var alice = Library(game.Alice);
        var bob = Library(game.Bob);
        var card = Put(game, ZoneType.Graveyard);
        Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{R}{R}");
        game.Script(game.Alice).QueueX(3);
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        var original = game.Services.Stack.GetAll().OfType<Spell>().Single();
        var copier = opponentCopies ? game.Bob : game.Alice;
        using (game.Game.EnterScope())
            Majik.Core.Services.SpellCopier.PushCopyOfTopSpell(game.Services.Stack, original, copier);
        var copy = (Spell)game.Services.Stack.Top!;
        copy.IsCopy.Should().BeTrue();
        copy.ChosenX.Should().Be(3, "a copy has the same X (CR 707.10)");

        await game.ResolveAsync();

        game.Services.Stack.GetAll().Should().BeEmpty();
        var mine = opponentCopies ? 3 : 6;
        alice.Take(mine).Should().OnlyContain(c => c.Zone == ZoneType.Exile && Holds(game.Alice, c));
        Library(game.Alice).Should().Equal(alice.Skip(mine));
        if (opponentCopies)
            bob.Take(3).Should().OnlyContain(c => c.Zone == ZoneType.Exile && Holds(game.Bob, c));
        Library(game.Bob).Should().Equal(bob.Skip(opponentCopies ? 3 : 0));
        card.Zone.Should().Be(ZoneType.Exile);
        game.Players.SelectMany(p => new[] { p.Zones.Graveyard, p.Zones.Hand, p.Zones.Exile })
            .SelectMany(z => z.GetCards()).Count(c => c.Name == Festival).Should().Be(1, "the copy is no card (CR 707.10a)");
    }

    /// <summary>CR 702.180a: the harmonized spell is exiled on every exit; the hand cast is not.</summary>
    [Theory]
    [InlineData("resolves", null)]
    [InlineData("Counterspell", "{U}{U}")]
    [InlineData("Remand", "{U}{1}")]
    [InlineData("Venser, Shaper Savant", "{U}{U}{2}")]
    public async Task EveryExitOfTheHarmonizedSpell_ExilesIt(string answer, string? mana)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        Stock(game, game.Alice, "Forest", "Mountain", "Island");
        Stock(game, game.Bob, "Island");
        var library = Library(game.Alice);
        var card = Put(game, ZoneType.Graveyard);
        Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{R}{R}");
        game.Script(game.Alice).QueueX(3);
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        if (mana is not null)
        {
            var response = game.Place(game.Bob, answer, ZoneType.Hand);
            game.AddMana(game.Bob, mana);
            if (answer.StartsWith("Venser", StringComparison.Ordinal))
                game.Script(game.Bob).QueueTargets([game.Services.Stack.GetAll().Single()]);
            (await game.CastAsync(game.Bob, response,
                    answer.StartsWith("Venser", StringComparison.Ordinal) ? [] : [game.Services.Stack.GetAll().Single()]))
                .Should().BeTrue();
        }

        await game.ResolveAsync();

        card.Zone.Should().Be(ZoneType.Exile);
        game.Alice.Zones.Hand.GetCards().Should().NotContain(card);
        Library(game.Alice).Should().Equal(mana is null ? [] : library, "a spell that left the stack exiles nothing");
    }

    /// <summary>CR 800.4a: the caster leaves with the spell on the stack, or after it has exiled their cards.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheCasterLeaving_TakesTheSpellAndTheirCards(bool resolved)
    {
        using var game = Seats(4);
        game.SetTurn(game.Alice);
        Stock(game, game.Alice, "Forest", "Mountain", "Island");
        var card = Put(game, ZoneType.Graveyard);
        Creature(game, "Hill Giant");
        game.AddMana(game.Alice, "{R}{R}");
        game.Script(game.Alice).QueueX(3);
        game.Script(game.Alice).QueueChoice(options => options);
        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        if (resolved) await game.ResolveAsync();

        var concession = game.Game.ConcedeWhenNextChecked(game.Alice);
        await game.ResolveAsync();
        await concession.WaitAsync(HangGuard.Bound);

        game.Game.Departures.Should().ContainSingle().Which.Player.Should().BeSameAs(game.Alice);
        game.Services.Stack.GetAll().Should().BeEmpty();
        game.Players.Skip(1).Should().OnlyContain(p => p.Zones.Exile.GetCards().Count() == 0);
        game.Alice.Zones.Exile.GetCards().Should().BeEmpty("their objects left the game");
    }

    /// <summary>CR 107.3a, 702.180: a player's seat casts it by its option and answers the X and creature prompts; a game
    /// saved with the spell on the stack and one saved after it resolved restore the same cards and permissions.</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task ASeatCastsItThroughTheFacade_AndASavedGameReplaysIt(int seats)
    {
        LiveTable Position()
        {
            var you = new Seat(Battlefield: ["Hill Giant", "Mountain", "Mountain", "Mountain", "Mountain"],
                Graveyard: [Festival], Library: ["Forest", "Grizzly Bears", "Island", "Swamp", "Plains", "Forest"]);
            var other = new Seat(Library: ["Island", "Island", "Island", "Island"]);
            var made = seats switch
            {
                2 => LiveTable.Create(you, other),
                3 => LiveTable.Create(you, other, other),
                _ => LiveTable.Create(you, other, other, other),
            };
            made.XAnswer = 3;
            return made;
        }

        var table = Position();
        using var facade = table.Facade;
        var card = table.In(table.Alice, ZoneType.Graveyard, Festival);
        GameSnapshot? onStack = null, after = null;
        table.Observe = prompt =>
        {
            if (!prompt.ExpectedKinds.Contains(nameof(PassPriorityCommand))) return;
            if (facade.LiveStack.Count == 1) onStack ??= facade.SaveSnapshot();
            else if (onStack is not null) after ??= facade.SaveSnapshot();
        };
        await table.RunAsync(table.InMain(() => new CastSpellCommand(card.InstanceId, [], null, null, "harmonize")),
            maxTurns: 1);

        table.Problems.Should().BeEmpty();
        card.Zone.Should().Be(ZoneType.Exile);
        table.Prompts.Should().Contain(p => p.ExpectedKinds.Contains(nameof(ChooseXCommand)));
        onStack.Should().NotBeNull();
        after.Should().NotBeNull();

        using var cast = await GameFacade.FromSnapshot(onStack!, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var spell = cast.LiveStack.GetAll().OfType<Spell>().Single();
        spell.ChosenX.Should().Be(3);
        spell.ExileWhenLeavesStack.Should().BeTrue();

        using var restored = await GameFacade.FromSnapshot(after!, () => Position().Facade).WaitAsync(HangGuard.Bound);
        var exiled = restored.Alice.Zones.Exile.GetCards();
        exiled.Should().HaveCount(4);
        exiled.Select(c => c.Name).Should().BeEquivalentTo(facade.Alice.Zones.Exile.GetCards().Select(c => c.Name));
        exiled.Where(c => c.Name != Festival).Should().OnlyContain(c => Holds(restored.Alice, c));
    }

    /// <summary>CR 601.2b, 601.2f: the seat is told every X its creature's power pays for; that creature's own mana is not
    /// counted.</summary>
    [Theory]
    [InlineData("Craw Wurm", "{R}{R}{1}", 7)]
    [InlineData("Craw Wurm", "{R}{R}", 6)]
    [InlineData("Elvish Mystic", "{R}{R}{1}", 2)]
    public async Task TheXASeatIsOffered_CountsTheTappedCreature(string creature, string pool, int most)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < 10; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var card = Put(game, ZoneType.Graveyard);
        var tapped = Creature(game, creature);
        game.AddMana(game.Alice, pool);
        var seat = new RemoteAgent(game.Alice, id => id == card.InstanceId ? card : null);
        int? offered = null;
        game.SetAgent(game.Alice, new Answering(game.Script(game.Alice), tapped, context =>
        {
            var asked = seat.ChooseXAsync(context, card);
            offered = seat.PendingPayload?.MaxX;
            seat.Submit(new ChooseXCommand(most) { PlayerId = game.Alice.Id });
            return asked;
        }));

        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();

        offered.Should().Be(most);
        tapped.IsTapped.Should().BeTrue();
        game.Alice.ManaPool.IsEmpty.Should().BeTrue();
        game.SetAgent(game.Alice, game.Script(game.Alice));
        await game.ResolveAsync();
        game.Alice.Zones.Exile.GetCards().Count(c => c.Name == "Forest").Should().Be(most);
    }

    [Theory]
    [InlineData(true, 10, 5)]
    [InlineData(false, 10, 5)]
    [InlineData(true, 12, 7)]
    [InlineData(false, 12, 7)]
    [InlineData(true, 40, 7)]
    [InlineData(false, 40, 7)]
    public async Task ABotTapsItsStrongestCreature_AndChoosesTheXItPaysFor(bool client, int library, int expected)
    {
        using var game = new TestGame();
        game.SetTurn(game.Alice);
        for (var i = 0; i < library; i++) game.Place(game.Alice, "Forest", ZoneType.Library);
        var card = Put(game, ZoneType.Graveyard);
        var wurm = Creature(game, "Craw Wurm");
        var bears = Creature(game, "Grizzly Bears");
        for (var i = 0; i < 3; i++) game.Place(game.Alice, "Mountain");
        game.SetAgent(game.Alice, client
            ? new Majik.Bot.BotPlayerAgent(game.Alice, new Majik.Bot.BotConfig("Default", PrioritySearchEnabled: false))
            : new HeuristicBotAgent());

        (await game.ActAsync(game.Alice, Harmonize(card))).Should().BeTrue();
        game.Services.Stack.GetAll().OfType<Spell>().Single().ChosenX.Should().Be(expected, "the Wurm pays for X up to seven, leaving five cards to draw");
        await game.ResolveAsync();

        wurm.IsTapped.Should().BeTrue();
        bears.IsTapped.Should().BeFalse();
        game.Alice.Zones.Exile.GetCards().Concat(game.Alice.Zones.Battlefield.GetCards()).Count(c => c.Name == "Forest")
            .Should().Be(expected, "the bot may have played one of the exiled cards since");
    }

    private sealed class Answering(ScriptedAgent script, Permanent tapped, Func<GameContext, Task<int>> x)
        : StubAgent, IPlayerAgent
    {
        public Task<int> ChooseXAsync(GameContext context, ICard source, CancellationToken ct) => x(context);

        public Task<IReadOnlyList<object>> ChooseAsync(GameContext context, ChoiceRequest request, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<object>>([tapped]);

        public Task<Majik.Core.Payments.PaymentAnswer> ChoosePaymentAsync(
            GameContext context, Majik.Core.Payments.PaymentRequest request, CancellationToken ct) =>
            script.ChoosePaymentAsync(context, request, ct);
    }
}
