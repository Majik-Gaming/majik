using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.Catalog;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.WholeCards;
using Majik.Core.CardText;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Events;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// CR 614.1c, 614.12, 701.20 — "As this land enters, you may reveal an X or Y card from your hand. If you don't, this
/// land enters tapped." Every card the family claims is put onto the battlefield in a real game: its controller
/// reveals a card of either type or none, is asked only while holding one, and the card shown stays where it is.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
[Trait("Category", "Guard")]
[CatalogOwner(typeof(RevealOrEntersTappedFamily))]
[PlaysFamily("reveal-or-enters-tapped")]
public sealed class RevealOrEntersTappedLinesInAGameTests
{
    private static WholeLineFamily Family => FamilyRegistry.LineFamily("reveal-or-enters-tapped");

    // The lands that show a basic land type, one of two; the games below put cards of those names in the hand.
    public static TheoryData<string> Cards() => Rows(oneType: false);

    // The lands that show one creature type (CR 205.3m), the second wording of the line.
    public static TheoryData<string> OneTypeCards() => Rows(oneType: true);

    private static TheoryData<string> Rows(bool oneType)
    {
        var rows = new TheoryData<string>();
        foreach (var name in Family.PlayedCards())
            if (Family.LinesOf(name).Any(line => line.Reading.Parameters.Contains(" or ", StringComparison.Ordinal)
                    && !line.Reading.Parameters.EndsWith(" or control", StringComparison.Ordinal)) != oneType) rows.Add(name);
        return rows;
    }

    // The one-type wording is played only on a card built from its definition: a hand-written factory keeps its own.
    public static bool Plays(CardEntity card, PrintedLine line) =>
        !FamilyCards.HandWritten(card.Name)
        || Family.Read(card, line) is { } read && read.Parameters.Contains(" or ", StringComparison.Ordinal)
            && !read.Parameters.EndsWith(" or control", StringComparison.Ordinal);

    // A whole card's game is the theory of its wording: one type shown, or one of two.
    public static IPlaysLine LineGame => CardLineGame.OfCard(name =>
    {
        var games = new RevealOrEntersTappedLinesInAGameTests();
        var parameters = Family.LinesOf(name).Single().Reading.Parameters;
        return parameters.Contains(" or ", StringComparison.Ordinal)
                && !parameters.EndsWith(" or control", StringComparison.Ordinal)
            ? games.HoweverItEnters_TheRevealIsAsked_AndHonoured(name)
            : games.ShowingACardOfTheType_LetsItEnterUntapped(name);
    });

    private static readonly Dictionary<string, string> CardOfType = new(StringComparer.Ordinal)
    {
        ["Dragon"] = "Shivan Dragon",
        ["Elf"] = "Llanowar Elves",
        ["Elemental"] = "Spark Elemental",
        ["Faerie"] = "Faerie Seer",
        ["Giant"] = "Hill Giant",
        ["Goblin"] = "Goblin Piker",
        ["Kithkin"] = "Goldmeadow Stalwart",
        ["Merfolk"] = "Merfolk of the Pearl Trident",
        ["Soldier"] = "Elite Vanguard",
        ["Treefolk"] = "Dungrove Elder",
    };

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(OneTypeCards))]
    public async Task ShowingACardOfTheType_LetsItEnterUntapped(string name)
    {
        var parameters = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject.Parameters;
        var orControl = parameters.EndsWith(" or control", StringComparison.Ordinal);
        var shownName = CardOfType[parameters.Split(" or ")[0]];

        foreach (var played in new[] { true, false })
        foreach (var held in new[] { true, false })
        foreach (var controlled in new[] { true, false })
        foreach (var reveal in held ? new[] { true, false } : [false])
        {
            using var game = new TestGame();
            var shown = game.Place(game.Alice, held ? shownName : "Grizzly Bears", ZoneType.Hand);
            if (controlled) game.Place(game.Alice, shownName);
            // A card of the type an opponent holds or controls counts for neither half (CR 109.5).
            game.Place(game.Bob, shownName);
            game.Place(game.Bob, shownName, ZoneType.Hand);
            if (held) game.Script(game.Alice).QueueYesNo(reveal);
            var revealed = game.Record<CardRevealedEvent>();
            var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            // A color chosen as it enters, for the land that asks one.
            if (orControl) game.Script(game.Alice).QueueChoice(_ => [Majik.Core.ValueObjects.ManaColor.Red]);

            if (played) (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
            else await game.EnterAsync(game.Alice, land);

            var because = $"{name}: held {held}, controlled {controlled}, revealed {reveal}, played {played}";
            land.Zone.Should().Be(ZoneType.Battlefield, because);
            land.IsTapped.Should().Be(!(reveal || orControl && controlled), because);
            revealed.Select(e => e.Card).Should().Equal(reveal ? [shown] : [], because);
            shown.Zone.Should().Be(ZoneType.Hand, because);
        }
    }

    // The two types of the card's one line.
    private static (string First, string Second) TypesOf(string name)
    {
        var types = Family.LinesOf(name).Should().ContainSingle($"{name} prints the line once").Subject
            .Parameters.Split(" or ");
        return (types[0], types[1]);
    }

    /// <summary>A nonbasic land with one of the two types (CR 305.6): it is a card of that type.</summary>
    private static readonly string[] Nonbasic =
    [
        "Watery Grave", "Blood Crypt", "Temple Garden", "Steam Vents", "Sacred Foundry",
        "Stomping Ground", "Overgrown Tomb", "Hallowed Fountain", "Godless Shrine", "Breeding Pool",
    ];

    private static readonly string[] Basics = ["Plains", "Island", "Swamp", "Mountain", "Forest"];

    private static string NonbasicFor((string First, string Second) types) => Nonbasic.First(name =>
    {
        using var game = new TestGame();
        var card = game.Place(game.Alice, name, ZoneType.Hand);
        return new[] { types.First, types.Second }.Any(type => card.HasSubtype(Enum.Parse<Majik.Core.Cards.Types.CardSubtype>(type)));
    });

    /// <summary>Cards whose line does not hold yet: none.</summary>
    public static readonly IReadOnlyDictionary<string, string> NotYet = new Dictionary<string, string>(StringComparer.Ordinal);

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheNamedDeckGate_AdmitsTheLandsOfTheLine(int seats)
    {
        string[] lands =
        [
            "Choked Estuary", "Foreboding Ruins", "Fortified Village", "Frostboil Snarl", "Furycalm Snarl",
            "Game Trail", "Necroblossom Snarl", "Port Town", "Shineshadow Snarl", "Vineglimmer Snarl",
            "Temple of the Dragon Queen", "Rustic Clachan",
        ];

        var played = Family.PlayedCards();
        played.Should().Contain(lands);
        CardPlayability.RefusedIn(played, EmbeddedCardRepository.Shared, seats).Should().BeEmpty();
    }

    // ── The facade: the seat chooses which card to show, or none ──────

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AtTheTable_ThePlayerChoosesWhichCardToReveal(string name)
    {
        var (first, second) = TypesOf(name);

        // Each of the two cards in turn, whatever order the hand is in, then neither.
        foreach (var chosen in new[] { first, second, null })
        {
            var t = LiveTable.Create(new Seat(Hand: [name, first, second]), new Seat());
            var land = (Permanent)t.In(t.Alice, ZoneType.Hand, name);
            var held = new[] { first, second }.Select(n => t.In(t.Alice, ZoneType.Hand, n)).ToList();
            var asked = new List<PromptDto>();
            var revealed = new List<CardRevealedEvent>();
            t.Facade.EventBus.Subscribe<CardRevealedEvent>(revealed.Add);
            t.ChoiceAnswer = prompt =>
            {
                asked.Add(prompt);
                var pick = held.Where(c => c.Name == chosen).Select(c => c.InstanceId).ToList();
                return new ChoiceCommand(prompt.ChoiceView!.Kind, pick);
            };
            bool? tapped = null;

            await t.RunAsync(t.InMain(() => new PlayLandCommand(land.InstanceId), () => { tapped = land.IsTapped; return null; }));

            t.Problems.Should().BeEmpty();
            var prompt = asked.Should().ContainSingle($"{name} asks once").Subject;
            prompt.PlayerId.Should().Be(t.Alice.Id);
            (prompt.ChoiceView!.Kind, prompt.ChoiceView.Min, prompt.ChoiceView.Max).Should().Be(("PickOne", 0, 1),
                "the player picks one of the cards, or none (CR 701.20a)");
            prompt.ChoiceOptions!.Select(o => o.Id).Should().BeEquivalentTo(held.Select(c => c.InstanceId),
                "each card of either type can be the one shown");
            prompt.Label.Should().StartWith("Reveal ").And.Contain(first).And.Contain(second);
            tapped.Should().Be(chosen is null);
            if (chosen is null)
            {
                revealed.Should().BeEmpty();
            }
            else
            {
                var shown = revealed.Should().ContainSingle().Subject;
                shown.Card.Name.Should().Be(chosen);
                shown.Viewers.Should().BeNull("a card revealed this way is shown to every player (CR 701.20a)");
            }

            held.Should().OnlyContain(c => c.Zone == ZoneType.Hand, "revealing moves nothing (CR 701.20b)");
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task AtTheTable_WithNothingToReveal_NothingIsAsked(string name)
    {
        var (first, second) = TypesOf(name);
        var other = Basics.First(b => b != first && b != second);
        var t = LiveTable.Create(new Seat(Hand: [name, other]), new Seat(Hand: [first, second]));
        var land = (Permanent)t.In(t.Alice, ZoneType.Hand, name);
        var asked = new List<PromptDto>();
        t.ChoiceAnswer = prompt => { asked.Add(prompt); return null; };
        bool? tapped = null;

        await t.RunAsync(t.InMain(() => new PlayLandCommand(land.InstanceId), () => { tapped = land.IsTapped; return null; }));

        t.Problems.Should().BeEmpty();
        asked.Should().BeEmpty("neither her own hand's other card nor an opponent's cards can be revealed");
        tapped.Should().BeTrue();
    }

    // ── Every claimed card in a game ──────────────────────────────────

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task HoweverItEnters_TheRevealIsAsked_AndHonoured(string name)
    {
        var types = TypesOf(name);

        foreach (var shownName in new[] { types.First, types.Second, NonbasicFor(types) })
        foreach (var played in new[] { true, false })
        foreach (var reveal in new[] { true, false })
        {
            using var game = new TestGame();
            var shown = game.Place(game.Alice, shownName, ZoneType.Hand);
            game.Script(game.Alice).QueueYesNo(reveal);
            var revealed = game.Record<CardRevealedEvent>();
            var land = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

            if (played) (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(land))).Should().BeTrue();
            else await game.EnterAsync(game.Alice, land);

            var because = $"{name}, {shownName} {(reveal ? "revealed" : "not revealed")}, {(played ? "played" : "put")}";
            land.Zone.Should().Be(ZoneType.Battlefield, because);
            land.IsTapped.Should().Be(!reveal, because);
            revealed.Select(e => e.Card).Should().Equal(reveal ? [shown] : [], because);
            shown.Zone.Should().Be(ZoneType.Hand, because);
            game.Services.Stack.GetAll().Should().BeEmpty("a replacement effect uses no stack (CR 614.1)");
        }
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task WithNoCardOfEitherTypeInItsControllersHand_ItEntersTapped_Unasked(string name)
    {
        var (first, second) = TypesOf(name);
        using var game = new TestGame();
        foreach (var other in Basics.Where(b => b != first && b != second).Append("Wastes"))
            game.Place(game.Alice, other, ZoneType.Hand);
        game.Place(game.Bob, first, ZoneType.Hand);
        game.Place(game.Alice, second);   // on the battlefield, not in hand

        // Nothing is queued: a question would fail the test.
        var land = (Permanent)await game.EnterAsync(game.Alice, name);

        land.IsTapped.Should().BeTrue();
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public async Task UnderAPlayerWhoDoesNotOwnIt_ThatPlayersHandIsRead(string name)
    {
        var (first, _) = TypesOf(name);
        using var game = new TestGame();
        var shown = game.Place(game.Alice, first, ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        var revealed = game.Record<CardRevealedEvent>();
        var land = (Permanent)game.Place(game.Bob, name, ZoneType.Graveyard);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync([new(land, ZoneType.Battlefield, game.Alice)], Context(game));

        (land.Controller, land.IsTapped).Should().Be((game.Alice, false), "\"your hand\" is its controller's (CR 109.5)");
        revealed.Select(e => (e.Card, e.Player)).Should().Equal([(shown, game.Alice)]);
    }

    [ReleaseCardTheory]
    [Trait("ReleaseCohortFiltered", "check")]
    [MemberData(nameof(Cards))]
    public void AMoveThatCannotAsk_EntersTapped_AndReportsTheSkippedChoice(string name)
    {
        var (first, _) = TypesOf(name);
        using var game = new TestGame();
        game.Place(game.Alice, first, ZoneType.Hand);
        var skipped = new List<string>();
        game.Services.Zones.ChoiceReplacementSkipped += (card, _) => skipped.Add(card.Name);
        var revealed = game.Record<CardRevealedEvent>();

        var land = (Permanent)game.Enter(game.Alice, name);

        land.IsTapped.Should().BeTrue("CR 614.1c: if you don't, it enters tapped");
        skipped.Should().Equal(name);
        revealed.Should().BeEmpty();
    }

    // ── Several at once, other effects, a return ──────────────────────

    [Fact]
    public async Task TwoEnteringAtOnce_MayEachRevealTheSameCard()
    {
        using var game = new TestGame();
        var mountain = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var trail = (Permanent)game.Place(game.Alice, "Game Trail", ZoneType.Hand);
        var snarl = (Permanent)game.Place(game.Alice, "Furycalm Snarl", ZoneType.Hand);
        var script = game.Script(game.Alice);
        script.QueueYesNo(true);
        script.QueueYesNo(true);
        var revealed = game.Record<CardRevealedEvent>();

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(trail, ZoneType.Battlefield), new(snarl, ZoneType.Battlefield)], Context(game));

        new[] { trail.IsTapped, snarl.IsTapped }.Should().Equal(false, false);
        revealed.Select(e => e.Card).Should().Equal(mountain, mountain);
    }

    [Fact]
    public async Task Thalia_StillTapsIt_AfterTheReveal()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);
        var revealed = game.Record<CardRevealedEvent>();

        var land = (Permanent)await game.EnterAsync(game.Alice, "Game Trail");

        land.IsTapped.Should().BeTrue();
        revealed.Should().ContainSingle();
    }

    /// <summary>CR 616.1 — with Spelunking ("lands you control enter untapped") the controller orders the two.</summary>
    [Fact]
    public async Task AgainstSpelunking_TheControllerChoosesTheOrder()
    {
        var results = new List<bool>();
        foreach (var order in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Spelunking");
            game.Place(game.Alice, "Mountain", ZoneType.Hand);
            var script = game.Script(game.Alice);
            script.QueueReplacementOrder(order);
            script.QueueYesNo(false);

            results.Add(((Permanent)await game.EnterAsync(game.Alice, "Game Trail")).IsTapped);

            script.ReplacementOrdersAsked.Should().ContainSingle();
        }

        results.Should().BeEquivalentTo([false, true]);
    }

    /// <summary>CR 400.7 — the card that left and came back is a new object: it is asked again, of the hand then.</summary>
    [Fact]
    public async Task TheReturnedCard_AsksAgain()
    {
        using var game = new TestGame();
        var land = (Permanent)await game.EnterAsync(game.Alice, "Game Trail");
        land.IsTapped.Should().BeTrue();
        game.Place(game.Alice, "Forest", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(true);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(land, ZoneType.Battlefield, ZoneType.Exile);
        await game.EnterAsync(game.Alice, land);

        land.IsTapped.Should().BeFalse();
    }

    /// <summary>A scripted seat with no answer queued fails the game: the question is never read as "no".</summary>
    [Fact]
    public async Task AnUnqueuedAnswer_Fails_RatherThanDeclining()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var land = game.Place(game.Alice, "Game Trail", ZoneType.Hand);

        var enter = () => game.EnterAsync(game.Alice, land);

        await enter.Should().ThrowAsync<InvalidOperationException>();
        land.Zone.Should().Be(ZoneType.Hand);
    }

    // ── Copies (CR 707.2) ─────────────────────────────────────────────

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATokenCopy_AsksAsItEnters(bool reveal)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, "Game Trail");
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        game.Script(game.Alice).QueueYesNo(reveal);

        using var scope = game.Game.EnterScope();
        var tokens = await TokenFactory.CreateCopiesAsync(original, game.Alice, Context(game), zones: game.Services.Zones);

        tokens.Should().ContainSingle().Which.IsTapped.Should().Be(!reveal);
    }

    /// <summary>CR 616.1, 707.2 — Vesuva's copy has the line and asks, and enters tapped by Vesuva's own words.</summary>
    [Fact]
    public async Task VesuvasCopy_Asks_AndStillEntersTapped()
    {
        using var game = new TestGame();
        var original = game.Place(game.Bob, "Game Trail");
        game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var copy = (Permanent)game.Place(game.Alice, "Vesuva", ZoneType.Hand);
        game.Script(game.Alice).QueueFromBattlefield(original);
        game.Script(game.Alice).QueueYesNo(true);
        var revealed = game.Record<CardRevealedEvent>();

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(copy))).Should().BeTrue();

        game.Services.Effects.Compute(copy).Name.Should().Be("Game Trail");
        copy.IsTapped.Should().BeTrue();
        revealed.Should().ContainSingle();
    }

    // ── Forks, save and replay, cancelling ────────────────────────────

    /// <summary>A fork and a fork of the fork each read their own hand, and change nothing of the game they were taken
    /// from: a land moved there with no seat to ask enters tapped.</summary>
    [Fact]
    public void ForkedGames_LeaveTheLiveGameAlone()
    {
        using var live = new TestGame();
        live.Place(live.Alice, "Mountain", ZoneType.Hand);
        var land = (Permanent)live.Place(live.Alice, "Game Trail", ZoneType.Hand);

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        foreach (var fork in new[] { child, parent })
        {
            using (fork.Driver.Open())
                fork.Game.Services.Zones.MoveCard(fork.State.CardMap[land.InstanceId], ZoneType.Hand,
                    ZoneType.Battlefield, fork.State.Players[0]);
            ((Permanent)fork.State.CardMap[land.InstanceId]).IsTapped.Should().BeTrue();
            land.Zone.Should().Be(ZoneType.Hand);
        }
    }

    /// <summary>A game saved with the land in hand, and a replay of it, show the card the player chose.</summary>
    [Theory]
    [InlineData("Forest")]
    [InlineData(null)]
    public async Task PlayingIt_SurvivesSaveAndReplay(string? chosen)
    {
        const int seed = 4870;
        static GameFacade Position() =>
            LiveTable.Create(new Seat(Hand: ["Game Trail", "Mountain", "Forest"]), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var asked = await PlayToTheReveal(live, prompts.Reader);
            var pick = live.Alice.Zones.Hand.GetCards().Where(c => c.Name == chosen).Select(c => c.InstanceId).ToList();
            await live.SubmitAsync(new ChoiceCommand(asked.ChoiceView!.Kind, pick) { PlayerId = asked.PlayerId })
                .WaitAsync(HangGuard.Bound);
            await Read(prompts.Reader);

            Land(live).IsTapped.Should().Be(chosen is null);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);

            Land(replay).IsTapped.Should().Be(chosen is null);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Permanent Land(GameFacade game) =>
            game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == "Game Trail");
    }

    /// <summary>A game stopped while the reveal is being asked takes no "if you don't": the land has not entered.</summary>
    [Fact]
    public async Task AGameStoppedAtThePrompt_LeavesTheLandInHand()
    {
        using var live = LiveTable.Create(new Seat(Hand: ["Game Trail", "Mountain"]), new Seat()).Facade;
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(1), ct: stop.Token);
        await PlayToTheReveal(live, prompts.Reader);

        await stop.CancelAsync();
        var game = async () => await live.FullGameTask!.WaitAsync(HangGuard.Bound);

        await game.Should().ThrowAsync<OperationCanceledException>();
        live.Alice.Zones.Hand.GetCards().Should().Contain(c => c.Name == "Game Trail");
        live.Alice.Zones.Battlefield.GetCards().Should().NotContain(c => c.Name == "Game Trail");
    }

    // Pass until Alice may play Game Trail, play it, and return the prompt that asks what to reveal.
    private static async Task<PromptDto> PlayToTheReveal(GameFacade live, ChannelReader<PromptDto> prompts)
    {
        var land = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == "Game Trail");
        var prompt = await Read(prompts);
        var played = false;
        while (!played)
        {
            GameCommand command = prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.PlayableLandIds.Contains(land.InstanceId) == true
                ? new PlayLandCommand(land.InstanceId)
                : SnapshotReplayTests.NextCommand(live, prompt);
            played = command is PlayLandCommand;
            await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
            prompt = await Read(prompts);
        }

        prompt.ChoiceView!.Kind.Should().Be("PickOne");
        return prompt;
    }

    private static Task<PromptDto> Read(ChannelReader<PromptDto> prompts) =>
        prompts.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(101), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static ResolutionContext Context(TestGame game) =>
        new(game.Alice, null, game.Context(game.Alice), []);
}
