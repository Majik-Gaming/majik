using System.Collections.Frozen;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.CardText;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Counters;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Rules;
using Majik.Core.Simulation;
using Majik.Core.StateMachine;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 603.6c, 607.2a, 400.7, 110.2a — a linked exile and "When ... leaves the battlefield, return the exiled card(s) to the
/// battlefield under its owner's control", played on each card: the exiling line records what it takes, and only the object
/// that exiled it gives it back, to its owner, whoever controls the permanent as it leaves.
/// </summary>
public sealed partial class LeavesReturnExiledLinesInAGameTests
{
    public static TheoryData<string> ReturningCards() => CardsReading(hideaway: false);

    public static TheoryData<string, int> ReturningCardsAtSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var name in Family.PlayedCards())
        {
            if (Family.LinesOf(name).Single().Reading.Parameters == "this") continue;
            data.Add(name, 2);
            data.Add(name, 4);
        }
        return data;
    }

    // What each card can exile: an opponent's, of the kind its own words ask.
    private static readonly FrozenDictionary<string, string[]> Victims = new Dictionary<string, string[]>
    {
        ["Faceless Butcher"] = ["Grizzly Bears"],
        ["Fiend Hunter"] = ["Grizzly Bears"],
        ["Journey to Nowhere"] = ["Grizzly Bears"],
        ["Leonin Relic-Warder"] = ["Sol Ring"],
        ["Oblivion Ring"] = ["Grizzly Bears"],
        ["Petradon"] = ["Forest", "Plains"],
        ["Petravark"] = ["Forest"],
        ["Slithery Stalker"] = ["Grizzly Bears"],
    }.ToFrozenDictionary();

    private static TestGame Table(int seats = 2) => seats == 2
        ? new TestGame(Deck(), Deck())
        : new TestGame(Deck(), Deck(), Deck(), dave: Deck());

    private static TestSeat Deck() => new(Deck: Lands);

    private static List<Card> PlaceVictims(TestGame game, string name, Player owner)
    {
        // A group of permanents the bearer controls can include another player's cards (CR 109.5, 110.2a).
        var printed = EmbeddedCardRepository.Shared.GetByName(name)!;
        var sweepsOwnGroup = PrintedLines.Of(printed).Any(line => line.RecordText.EndsWith(
            ", exile all other permanents you control.", StringComparison.Ordinal));
        if (!sweepsOwnGroup) return [.. Victims[name].Select(victim => game.Place(owner, victim))];

        var creature = (Permanent)game.Place(owner, "Grizzly Bears");
        var land = (Permanent)game.Place(owner, "Forest");
        creature.ChangeController(game.Alice);
        land.ChangeController(game.Alice);
        return [creature, land];
    }

    private static async Task<Permanent> Enter(TestGame game, string name, IReadOnlyList<Card> victims, Player? by = null)
    {
        var player = by ?? game.Alice;
        game.Script(player).QueueTargets([.. victims]);
        game.Script(player).QueueYesNo(true);
        var bearer = (Permanent)game.Enter(player, name);
        await game.ResolveAsync();
        return bearer;
    }

    private static async Task Leaves(TestGame game, Permanent bearer, ZoneType to = ZoneType.Graveyard)
    {
        game.Leave(bearer, to);
        await game.ResolveAsync();
    }

    // CR 110.2a: each card comes back under its owner's control, as a new object, and only then.
    [Theory]
    [MemberData(nameof(ReturningCardsAtSeats))]
    public async Task TheExiledCardsComeBackToTheirOwnersWhenItLeaves(string name, int seats)
    {
        using var game = Table(seats);
        var victims = PlaceVictims(game, name, game.Bob);
        var refs = victims.Select(card => card.Ref).ToList();
        var bearer = await Enter(game, name, victims);
        victims.Should().OnlyContain(card => card.Zone == ZoneType.Exile);

        await Leaves(game, bearer);

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield && ReferenceEquals(((Permanent)card).Controller, game.Bob));
        victims.Select(card => card.Ref).Should().NotIntersectWith(refs);
    }

    // CR 110.2a, 108.3: the permanent changed control; the card still returns to its owner.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task AStolenBearerStillReturnsTheCardsToTheirOwner(string name)
    {
        using var game = Table(4);
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        bearer.ChangeController(game.Carol);

        await Leaves(game, bearer, ZoneType.Exile);

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield && ReferenceEquals(((Permanent)card).Controller, game.Bob));
    }

    // CR 603.10, 607.2a: it left before its entry trigger resolved, so the card is exiled for good.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task LeavingBeforeTheExileResolvesExilesForGood(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        game.Script(game.Alice).QueueTargets([.. victims]);
        game.Script(game.Alice).QueueYesNo(true);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            game.Leave(bearer, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });

        await game.ResolveAsync();

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
    }

    // CR 400.7: the returned object exiles anew; the old trigger gives back only the old object's cards.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task ABlinkedBearerKeepsNoMemoryOfTheFirstCards(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        var second = PlaceVictims(game, name, game.Bob);
        game.Script(game.Alice).QueueTargets([.. second]);
        game.Script(game.Alice).QueueYesNo(true);

        game.Leave(bearer, ZoneType.Exile);
        game.Services.Zones.MoveCard(bearer, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        second.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
        bearer.ExiledBy(bearer.Ref).Should().BeEquivalentTo(second);
    }

    // CR 400.7: a card that left exile is a new object, and is not one of them.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task ACardThatLeftExileIsNotReturnedToTheBattlefield(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        game.Services.Zones.MoveCard(victims[0], ZoneType.Exile, ZoneType.Graveyard, game.Bob);

        await Leaves(game, bearer);

        victims[0].Zone.Should().Be(ZoneType.Graveyard);
        victims.Skip(1).Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
    }

    // CR 800.4a: the owner left the game, and their card with them.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task AnOwnerWhoLeftTheGameGetsNothingBack(string name)
    {
        using var game = Table(4);
        var victims = PlaceVictims(game, name, game.Carol);
        var bearer = await Enter(game, name, victims);
        game.Game.Leave(game.Carol, LeaveReason.Conceded);

        await Leaves(game, bearer);

        victims.Should().NotContain(card => card.Zone == ZoneType.Battlefield);
    }

    // The link is part of a game's state: a simulated copy of the game reads it too.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task ASimulatedCopyOfTheGameReturnsItsOwnCards(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        var copy = GameStateCloner.Clone(game.Players);

        var simulated = copy.PlayerMap[game.Alice].Game!;
        using (simulated.EnterScope())
        {
            var there = (Permanent)copy.CardMap[bearer.InstanceId];
            there.ExiledBy(there.Ref).Select(card => card.InstanceId)
                .Should().BeEquivalentTo(victims.Select(card => card.InstanceId));
        }
    }

    // CR 607.2a, 707.2: a copy exiles for itself and gives back its own, not the original's.
    [Fact]
    public async Task ACloneOfFiendHunterReturnsOnlyItsOwnCard()
    {
        using var game = Table();
        var first = game.Place(game.Bob, "Grizzly Bears");
        var second = game.Place(game.Bob, "Hill Giant");
        var original = await Enter(game, "Fiend Hunter", [first]);
        game.Script(game.Alice).QueueFromPile(original);
        game.Script(game.Alice).QueueTargets([second]);
        game.Script(game.Alice).QueueYesNo(true);
        var copy = (Permanent)await game.EnterAsync(game.Alice, "Clone");
        await game.ResolveAsync();
        second.Zone.Should().Be(ZoneType.Exile);

        await Leaves(game, copy);

        second.Zone.Should().Be(ZoneType.Battlefield);
        first.Zone.Should().Be(ZoneType.Exile);
    }

    // CR 303.4f, 603.6a, 306.5b: an Aura chooses its host as it returns, and a planeswalker enters with its loyalty.
    [Theory]
    [InlineData("Pacifism")]
    [InlineData("Jace Beleren")]
    public async Task OblivionRingReturnsAnAuraOrAPlaneswalker(string victimName)
    {
        using var game = Table();
        var bears = game.Place(game.Bob, "Grizzly Bears");
        Card victim;
        if (victimName == "Pacifism")
        {
            game.Script(game.Bob).QueueTargets([bears]);
            victim = await game.EnterAsync(game.Bob, victimName);
        }
        else victim = game.Place(game.Bob, victimName);
        var ring = await Enter(game, "Oblivion Ring", [victim]);
        victim.Zone.Should().Be(ZoneType.Exile);

        game.Script(game.Bob).QueueFromPile(bears);
        await Leaves(game, ring);

        victim.Zone.Should().Be(ZoneType.Battlefield);
        var returned = (Permanent)victim;
        if (victimName == "Pacifism") returned.AttachedTo.Should().BeSameAs(bears);
        else returned.Counters.Count(CounterType.Loyalty).Should().Be(3);
    }

    // CR 115.1: "another target nonland permanent" is not itself and not a land.
    [Fact]
    public async Task OblivionRingCannotTakeALandOrItself()
    {
        using var game = Table();
        var forest = game.Place(game.Bob, "Forest");
        var ring = await Enter(game, "Oblivion Ring", []);

        forest.Zone.Should().Be(ZoneType.Battlefield);
        ring.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 903.9a: a commander's owner may move it from exile to the command zone, which ends the link.
    [Fact]
    public async Task ACommanderMovedToTheCommandZoneStaysThere()
    {
        using var game = new TestGame(
            format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]));
        var commander = game.Enter(game.Bob, game.CommandersOf(game.Bob)[0]);
        await game.ResolveAsync();
        game.Script(game.Bob).QueueYesNo(true);
        var hunter = await Enter(game, "Fiend Hunter", [commander]);
        commander.Zone.Should().Be(ZoneType.Command);

        await Leaves(game, hunter);

        commander.Zone.Should().Be(ZoneType.Command);
    }

    // CR 607.2a: nothing reads an exile with no linked line beside it, so it records nothing.
    [Fact]
    public async Task AnUnlinkedExileRecordsNothing()
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Walking Corpse");
        game.Script(game.Alice).QueueTargets([victim]);
        var bearer = (Permanent)game.Enter(game.Alice, "Devout Lightcaster");
        await game.ResolveAsync();

        bearer.ExiledBy(bearer.Ref).Should().BeEmpty();
    }

    // CR 603.6c, 800.4a: a permanent that leaves the game with its owner has left the battlefield, and the trigger is the
    // player's who controlled it then.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task ABearerThatLeavesTheGameWithItsOwnerReturnsTheCards(string name)
    {
        using var game = Table(4);
        var victims = PlaceVictims(game, name, game.Carol);
        var bearer = await Enter(game, name, victims);
        bearer.ChangeController(game.Bob);
        game.SetTurn(game.Bob);

        using (game.Game.EnterScope()) game.Game.Leave(game.Alice, LeaveReason.Conceded);
        await game.ResolveAsync();

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield && ReferenceEquals(((Permanent)card).Controller, game.Carol));
    }

    // CR 607.2a, 707.2, 707.7: as a copy of another it has that card's abilities, which exiled nothing; as itself again, its own
    // trigger returns the card its own ability exiled.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ABearerThatBecameACopyReturnsItsCardOnlyAsItselfAgain(bool endsFirst)
    {
        using var game = Table();
        var victim = game.Place(game.Bob, "Grizzly Bears");
        var bearer = await Enter(game, "Fiend Hunter", [victim]);
        var butcher = (Permanent)game.Place(game.Alice, "Faceless Butcher");
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, bearer, butcher, expiresAtEndOfTurn: true);
        if (endsFirst) await game.RunTurnAsync(game.Alice);

        await Leaves(game, bearer);

        victim.Zone.Should().Be(endsFirst ? ZoneType.Battlefield : ZoneType.Exile);
    }

    // CR 111.7: an exiled token ceases to exist, and never comes back.
    [Fact]
    public async Task AnExiledTokenNeverReturns()
    {
        using var game = Table();
        var token = (Permanent)game.Place(game.Bob, "Grizzly Bears");
        token.IsToken = true;
        var bearer = await Enter(game, "Journey to Nowhere", [token]);
        game.Bob.Zones.Battlefield.GetCards().Should().BeEmpty();

        await Leaves(game, bearer);

        game.Bob.Zones.Battlefield.GetCards().Should().BeEmpty();
    }

    // CR 903.9a: the owner leaves the commander in exile, so it is still the exiled card.
    [Fact]
    public async Task ACommanderLeftInExileReturns()
    {
        using var game = new TestGame(
            format: GameFormat.Commander,
            alice: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]),
            bob: new TestSeat(Commanders: ["Isamaru, Hound of Konda"]));
        var commander = game.Enter(game.Bob, game.CommandersOf(game.Bob)[0]);
        await game.ResolveAsync();
        game.Script(game.Bob).QueueYesNo(false);
        var hunter = await Enter(game, "Fiend Hunter", [commander]);
        commander.Zone.Should().Be(ZoneType.Exile);

        await Leaves(game, hunter);

        commander.Zone.Should().Be(ZoneType.Battlefield);
    }

    // CR 603.5: "you may" is asked as it resolves, and "no" exiles nothing.
    [Theory]
    [InlineData("Fiend Hunter")]
    [InlineData("Leonin Relic-Warder")]
    public async Task DecliningExilesNothing(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        game.Script(game.Alice).QueueTargets([.. victims]);
        game.Script(game.Alice).QueueYesNo(false);
        var bearer = (Permanent)game.Enter(game.Alice, name);
        await game.ResolveAsync();

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
        bearer.ExiledBy(bearer.Ref).Should().BeEmpty();

        await Leaves(game, bearer);

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield);
    }

    // CR 115.1: these lines name no controller, so your own permanent is as good a target, and it comes back to you.
    [Theory]
    [InlineData("Journey to Nowhere")]
    [InlineData("Leonin Relic-Warder")]
    public async Task YourOwnPermanentIsExiledAndComesBackToYou(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Alice);
        var bearer = await Enter(game, name, victims);
        victims.Should().OnlyContain(card => card.Zone == ZoneType.Exile);

        await Leaves(game, bearer);

        victims.Should().OnlyContain(card => card.Zone == ZoneType.Battlefield && ReferenceEquals(((Permanent)card).Controller, game.Alice));
    }

    // CR 608.2b, 603.6a: with one land gone the other is still exiled; with both exiled they come back in one entry, each to its owner.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PetradonExilesWhatIsStillLegalAndReturnsItTogether(bool oneLeaves)
    {
        using var game = Table(4);
        var forest = game.Place(game.Bob, "Forest");
        var plains = game.Place(game.Carol, "Plains");
        game.Script(game.Alice).QueueTargets([forest, plains]);
        var bearer = (Permanent)game.Enter(game.Alice, "Petradon");
        game.Script(game.Alice).QueuePriorityAt(StepStateType.PreCombatMain, _ =>
        {
            if (oneLeaves) game.Leave(forest, ZoneType.Graveyard);
            return PriorityAction.Pass;
        });
        await game.ResolveAsync();
        plains.Zone.Should().Be(ZoneType.Exile);

        await Leaves(game, bearer);

        forest.Zone.Should().Be(oneLeaves ? ZoneType.Graveyard : ZoneType.Battlefield);
        game.Carol.Zones.Battlefield.GetCards().Should().Contain(plains);
        if (!oneLeaves) game.Bob.Zones.Battlefield.GetCards().Should().Contain(forest);
    }

    // The bot looks ahead in a fork: the bearer leaves there, its cards come back there, and the game is unchanged.
    [Theory]
    [MemberData(nameof(ReturningCards))]
    public async Task AForkedGameReturnsItsOwnCards(string name)
    {
        using var game = Table();
        var victims = PlaceVictims(game, name, game.Bob);
        var bearer = await Enter(game, name, victims);
        var fork = SandboxGame.From(game.Players, new GameRandom(1), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);
        fork.State.IsComplete.Should().BeTrue();

        using (fork.Driver.Open())
        {
            var there = (Permanent)fork.State.CardMap[bearer.InstanceId];
            await fork.Game.Services.Zones.MoveCardAsync(there, ZoneType.Battlefield, ZoneType.Graveyard,
                ResolutionContext.For(there.Controller!, null, null, chosenTargets: null));
            await fork.Driver.PriorityRoundAsync();
        }

        victims.Should().OnlyContain(card => fork.State.CardMap[card.InstanceId].Zone == ZoneType.Battlefield);
        victims.Should().OnlyContain(card => card.Zone == ZoneType.Exile);
    }

    // CR 603.6c: saved with the return on the stack, the replayed game has the link and returns the card.
    [Fact]
    public async Task ASavedGameWithTheReturnOnTheStackReplays()
    {
        const int seed = 7114;
        using var game = Position();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = game.SubscribePrompts(prompt => prompts.Writer.TryWrite(prompt));
        await game.StartFullGameAsync(firstPlayerSlot: 0, maxTurns: 1, rng: new GameRandom(seed));
        PromptDto prompt;
        for (var seen = 0; ; seen++)
        {
            seen.Should().BeLessThan(200, "both spells are cast in the first main phase");
            prompt = await Next(prompts);
            if (Bears(game).Zone == ZoneType.Exile && game.LiveStack.Count == 1
                && game.Alice.Zones.Graveyard.GetCards().Any(c => c.Name == Journey)) break;
            var next = Bears(game).Zone == ZoneType.Exile ? "Disenchant" : Journey;
            var spell = game.Alice.Zones.Hand.GetCards().FirstOrDefault(c => c.Name == next);
            GameCommand command = prompt.ExpectedKinds.Contains(nameof(ChooseManaCommand)) ? new ChooseManaCommand([])
                : prompt.ExpectedKinds.Contains(nameof(ChooseTargetsCommand))
                    ? new ChooseTargetsCommand([next == Journey ? Bears(game).InstanceId
                        : game.Alice.Zones.Battlefield.GetCards().Single(c => c.Name == Journey).InstanceId])
                : spell is not null && prompt.LegalActions?.CastableCardIds.Contains(spell.InstanceId) == true
                    ? new CastSpellCommand(spell.InstanceId, [], null, null)
                    : SnapshotReplayTests.NextCommand(game, prompt);
            await game.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
        }

        var snapshot = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(game.SaveSnapshot()))!;
        var replayPrompts = Channel.CreateUnbounded<PromptDto>();
        using var replay = await GameFacade.FromSnapshot(snapshot, Position,
            onFacadeCreated: facade => facade.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p))).WaitAsync(HangGuard.Bound);
        var restored = await Next(replayPrompts);
        while (replayPrompts.Reader.TryRead(out var later)) restored = later;
        replay.LiveStack.Count.Should().Be(1);
        Bears(replay).Zone.Should().Be(ZoneType.Exile);

        while (replay.LiveStack.Count > 0)
        {
            await replay.SubmitAsync(new PassPriorityCommand { PlayerId = restored.PlayerId }).WaitAsync(HangGuard.Bound);
            restored = await Next(replayPrompts);
        }

        Bears(replay).Zone.Should().Be(ZoneType.Battlefield);

        static GameFacade Position()
        {
            using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            return LiveTable.Create(new Seat(Hand: [Journey, "Disenchant"], Battlefield: ["Plains", "Plains", "Plains", "Plains"]),
                new Seat(Battlefield: ["Grizzly Bears"])).Facade;
        }

        static ICard Bears(GameFacade facade) => facade.Seats.SelectMany(p =>
            p.Zones.Battlefield.GetCards().Concat(p.Zones.Exile.GetCards())).Single(c => c.Name == "Grizzly Bears");

        static Task<PromptDto> Next(Channel<PromptDto> from) => from.Reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    private const string Journey = "Journey to Nowhere";
}
