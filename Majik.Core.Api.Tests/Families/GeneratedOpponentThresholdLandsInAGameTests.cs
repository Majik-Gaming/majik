using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Decisions;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6519 — the ten lands that enter tapped unless you have two or more opponents and the eight that enter tapped
/// unless your opponents control eight or more lands (CR 614.1d, 614.12), played by name: the deck gate, their two
/// mana abilities, both sides of each number at two, three and four seats, and the cases where who is counted, what
/// is counted, the moment of the count or another effect could give the wrong answer.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedOpponentThresholdLandsInAGameTests
{
    private const string Promenade = "Bountiful Promenade";
    private const string Fen = "Turbulent Fen";

    private static readonly (string Name, string First, string Second)[] OpponentCountLands =
    [
        (Promenade, "G", "W"),
        ("Luxury Suite", "B", "R"),
        ("Morphic Pool", "U", "B"),
        ("Rejuvenating Springs", "G", "U"),
        ("Sea of Clouds", "W", "U"),
        ("Spectator Seating", "R", "W"),
        ("Spire Garden", "R", "G"),
        ("Training Center", "U", "R"),
        ("Undergrowth Stadium", "B", "G"),
        ("Vault of Champions", "W", "B"),
    ];

    private static readonly (string Name, string First, string Second)[] OpponentsLandsLands =
    [
        ("Turbulent Crater", "B", "R"),
        (Fen, "B", "G"),
        ("Turbulent Moor", "W", "B"),
        ("Turbulent Shore", "W", "U"),
        ("Turbulent Springs", "U", "R"),
        ("Turbulent Steppe", "R", "W"),
        ("Turbulent Wetlands", "U", "B"),
        ("Turbulent Wilderness", "G", "U"),
    ];

    private static IEnumerable<(string Name, string First, string Second)> All => OpponentCountLands.Concat(OpponentsLandsLands);

    public static TheoryData<string> ByOpponents() => new(OpponentCountLands.Select(l => l.Name));

    public static TheoryData<string> ByOpponentsLands() => new(OpponentsLandsLands.Select(l => l.Name));

    public static TheoryData<string, string> Colours()
    {
        var data = new TheoryData<string, string>();
        foreach (var (name, first, second) in All)
        {
            data.Add(name, first);
            data.Add(name, second);
        }

        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void TheNamedDeckGate_AdmitsAllEighteen(int seats) =>
        CardPlayability.RefusedIn(All.Select(l => l.Name).ToArray(), EmbeddedCardRepository.Shared, seats)
            .Should().BeEmpty();

    /// <summary>CR 605.1a — tapped it pays nothing; untapped, each of its two colours pays once.</summary>
    [Theory]
    [MemberData(nameof(Colours))]
    public async Task EachManaMode_IsOneManaOfIt_AndTappedItPaysNothing(string name, string colour)
    {
        using var game = new TestGame();
        var tapped = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(tapped))).Should().BeTrue();
        tapped.IsTapped.Should().BeTrue("there is one opponent and no land of theirs");
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tapped, Tap(tapped, colour)));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("{T} cannot be paid by a tapped permanent (CR 107.5)");

        tapped.Untap();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tapped, Tap(tapped, colour)))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(colour)));
    }

    /// <summary>CR 102.2 — one opponent is not two; two and three are.</summary>
    [Theory]
    [MemberData(nameof(ByOpponents))]
    public async Task TwoSeats_Tapped_ThreeAndFour_Untapped(string name)
    {
        using var two = new TestGame();
        ((Permanent)await two.EnterAsync(two.Alice, name)).IsTapped.Should().BeTrue("one opponent");

        using var three = new TestGame(carol: new());
        ((Permanent)await three.EnterAsync(three.Alice, name)).IsTapped.Should().BeFalse("two opponents");

        using var four = new TestGame(carol: new(), dave: new());
        ((Permanent)await four.EnterAsync(four.Alice, name)).IsTapped.Should().BeFalse("three opponents");
    }

    /// <summary>CR 800.4a — a player who has lost or left is not an opponent.</summary>
    [Theory]
    [InlineData(3, 0, false)]
    [InlineData(3, 1, true)]
    [InlineData(4, 1, false)]
    [InlineData(4, 2, true)]
    public void OnlyOpponentsStillInTheGame_AreCounted(int seats, int left, bool tapped)
    {
        using var game = new TestGame(carol: new(), dave: seats > 3 ? new() : null);
        for (var i = 0; i < left; i++) game.Game.Leave(game.Players[seats - 1 - i], LeaveReason.Conceded);

        ((Permanent)game.Enter(game.Alice, Promenade)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 614.12, 800.4a — the count is of the players still in the game when the replacement is applied: one
    /// who concedes while the choice of another entry of the same move is waiting is not counted.</summary>
    [Fact]
    public async Task AnOpponentWhoConcedesWhileAnotherEntrysChoiceWaits_IsNotCounted()
    {
        using var game = new TestGame(carol: new());
        var agent = new ConcedesWhenAsked(() => game.Game.Leave(game.Carol, LeaveReason.Conceded));
        game.SetAgent(game.Alice, agent);
        var shock = game.Place(game.Alice, "Breeding Pool", ZoneType.Hand);
        var card = (Permanent)game.Place(game.Alice, Promenade, ZoneType.Hand);
        var context = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(shock, ZoneType.Battlefield), new(card, ZoneType.Battlefield)], context);

        agent.Asked.Should().Be(1);
        card.Zone.Should().Be(ZoneType.Battlefield);
        card.IsTapped.Should().BeTrue("Bob is the one opponent left");
    }

    [Theory]
    [MemberData(nameof(ByOpponentsLands))]
    public async Task SevenLandsOfTheOpponent_Tapped_Eight_Untapped(string name)
    {
        foreach (var lands in new[] { 7, 8 })
        {
            using var game = new TestGame();
            Lands(game, game.Bob, lands);

            ((Permanent)await game.EnterAsync(game.Alice, name)).IsTapped.Should().Be(lands < 8, $"{lands} lands");
        }
    }

    /// <summary>The opponents' lands are counted together, and your own are not among them.</summary>
    [Theory]
    [InlineData(4, 4, 0, false)]
    [InlineData(4, 3, 0, true)]
    [InlineData(8, 0, 0, false)]
    [InlineData(0, 8, 0, false)]
    [InlineData(7, 0, 10, true)]
    [InlineData(4, 3, 10, true)]
    public void AllOpponentsLands_AreCountedTogether(int bob, int carol, int yours, bool tapped)
    {
        using var game = new TestGame(carol: new());
        Lands(game, game.Bob, bob);
        Lands(game, game.Carol, carol);
        Lands(game, game.Alice, yours);

        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 800.4a — the lands of a player who has left are gone with them.</summary>
    [Fact]
    public void LandsOfAPlayerWhoConceded_AreNotCounted()
    {
        using var game = new TestGame(carol: new());
        Lands(game, game.Bob, 4);
        Lands(game, game.Carol, 4);
        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().BeFalse();

        game.Game.Leave(game.Carol, LeaveReason.Conceded);

        ((Permanent)game.Enter(game.Alice, "Turbulent Moor")).IsTapped.Should().BeTrue();
    }

    /// <summary>CR 108.3, 109.5 — "your opponents control" reads control: a land an opponent borrowed from you counts,
    /// one you borrowed from them does not.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void ABorrowedLand_CountsForWhoControlsIt(bool theyBorrowYours, bool tapped)
    {
        using var game = new TestGame();
        Lands(game, game.Bob, 7);
        if (theyBorrowYours) ControlledNotOwned.Put(game, owner: game.Alice, controller: game.Bob, "Forest");
        else ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, "Forest");

        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 613.1d — each permanent is read as it is now: an animated land is still a land.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void AnAnimatedLandCounts_AndOneThatStoppedBeingALandDoesNot(bool animated, bool tapped)
    {
        using var game = new TestGame();
        Lands(game, game.Bob, 7);
        var eighth = (Permanent)game.Place(game.Bob, animated ? "Forest" : "Darksteel Citadel");
        var ring = (Permanent)game.Place(game.Bob, "Sol Ring");
        using (game.Game.EnterScope())
        {
            if (animated) game.Services.Effects.Register(TypeEffects.AddType(eighth, Majik.Core.Cards.Types.CardType.Creature));
            else CopyEffects.RegisterCopy(game.Services.Effects, eighth, ring);
        }

        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 614.12 — an opponent's eighth land entering at the same time is not there yet.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AnEighthLandEnteringAtTheSameTime_IsNotCounted(bool landFirst)
    {
        using var game = new TestGame();
        Lands(game, game.Bob, 7);
        var mine = (Permanent)game.Place(game.Alice, Fen, ZoneType.Hand);
        var theirs = (Permanent)game.Place(game.Bob, "Forest", ZoneType.Hand);
        List<ZoneMove> moves = [new(theirs, ZoneType.Battlefield, game.Bob)];
        moves.Insert(landFirst ? 0 : moves.Count, new ZoneMove(mine, ZoneType.Battlefield, game.Alice));

        using (game.Game.EnterScope()) game.Services.Zones.MoveCardsTo(moves);

        mine.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 614.12 — two of these lands entering together do not see each other, and each is judged for its
    /// own controller.</summary>
    [Fact]
    public void TwoEnteringTogether_AreEachJudgedForTheirController_AndDoNotSeeEachOther()
    {
        using var game = new TestGame();
        Lands(game, game.Alice, 8);
        Lands(game, game.Bob, 7);
        var mine = (Permanent)game.Place(game.Alice, Fen, ZoneType.Hand);
        var theirs = (Permanent)game.Place(game.Bob, Fen, ZoneType.Hand);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(
                [new(mine, ZoneType.Battlefield, game.Alice), new(theirs, ZoneType.Battlefield, game.Bob)]);

        mine.IsTapped.Should().BeTrue("Bob controls seven lands and the one entering with it");
        theirs.IsTapped.Should().BeFalse("Alice controls eight");
    }

    /// <summary>CR 109.5, 614.12 — under a player who does not own it, that player's opponents are counted.</summary>
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void UnderAnotherPlayersControl_ThatPlayersOpponentsAreCounted(bool ownerHasEight, bool tapped)
    {
        using var game = new TestGame();
        Lands(game, ownerHasEight ? game.Bob : game.Alice, 8);

        var card = ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, Fen);

        card.IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 614.1 — an effect that puts it onto the battlefield tapped: the condition holding does not untap
    /// it.</summary>
    [Theory]
    [InlineData(Promenade)]
    [InlineData(Fen)]
    public void PutOntoTheBattlefieldTapped_ItStaysTapped(string name)
    {
        using var game = new TestGame(carol: new());
        Lands(game, game.Bob, 8);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(card, ZoneType.Battlefield, game.Alice, EntersTapped: true)]);

        card.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 707.2, 614.12 — a token copy has the line and is judged by its own controller's opponents.</summary>
    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void ATokenCopy_IsJudgedByItsOwnController(int lands, bool tapped)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Fen);
        Lands(game, game.Bob, lands - 1);

        using var scope = game.Game.EnterScope();
        var tokens = TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones);

        tokens.Should().ContainSingle().Which.IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 400.7 — the card that left and came back is judged again, by the lands there then.</summary>
    [Fact]
    public async Task TheReturnedCard_IsJudgedAgain()
    {
        using var game = new TestGame();
        var card = (Permanent)await game.EnterAsync(game.Alice, Fen);
        card.IsTapped.Should().BeTrue();
        Lands(game, game.Bob, 8);

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        card.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 614.1, 616.1 — another effect's "enters tapped" stays when the land's own condition holds.</summary>
    [Theory]
    [InlineData(Promenade)]
    [InlineData(Fen)]
    public async Task AnotherEffectThatTapsIt_Stays(string name)
    {
        using var game = new TestGame(carol: new());
        Lands(game, game.Bob, 8);
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");

        ((Permanent)await game.EnterAsync(game.Alice, name)).IsTapped.Should().BeTrue();
    }

    /// <summary>CR 616.1 — with Spelunking ("lands you control enter untapped") beside the land's own tap, its
    /// controller chooses the order, and so the result.</summary>
    [Theory]
    [InlineData(Promenade)]
    [InlineData(Fen)]
    public async Task AgainstSpelunking_TheControllerChoosesTheOrder(string name)
    {
        var results = new List<bool>();
        foreach (var order in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Spelunking");
            var script = game.Script(game.Alice);
            script.QueueReplacementOrder(order);

            results.Add(((Permanent)await game.EnterAsync(game.Alice, name)).IsTapped);

            script.ReplacementOrdersAsked.Should().ContainSingle();
        }

        results.Should().BeEquivalentTo([false, true]);
    }

    /// <summary>CR 305.7, 614.12 — under Blood Moon a nonbasic land is a Mountain with no such line.</summary>
    [Theory]
    [InlineData(Promenade)]
    [InlineData(Fen)]
    public async Task UnderBloodMoon_ItHasNoSuchLine(string name)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Blood Moon");

        ((Permanent)await game.EnterAsync(game.Alice, name)).IsTapped.Should().BeFalse();
    }

    /// <summary>The plan's bound: 100 lands enter together beside 100 lands of an opponent, with no prompt, stack
    /// object or tap event.</summary>
    [Theory]
    [InlineData(Fen, 100, false)]
    [InlineData(Fen, 7, true)]
    [InlineData(Promenade, 100, true)]
    public void AHundredEntries_AskNothingAndUseNoStack(string name, int theirs, bool tapped)
    {
        using var game = new TestGame();
        for (var i = 0; i < theirs; i++) game.Place(game.Bob, "Darksteel Citadel");
        var lands = Enumerable.Range(0, 100)
            .Select(_ => (Permanent)game.Place(game.Alice, name, ZoneType.Hand)).ToArray();
        var tappedEvents = game.Record<PermanentTappedEvent>();
        var stacked = game.Record<StackObjectAddedEvent>();

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(lands.Select(l => new ZoneMove(l, ZoneType.Battlefield)).ToList());

        lands.Should().OnlyContain(l => l.Zone == ZoneType.Battlefield && l.IsTapped == tapped);
        tappedEvents.Should().BeEmpty();
        stacked.Should().BeEmpty();
    }

    /// <summary>A fork and a fork of the fork each count their own opponents' lands, and change nothing of the game
    /// they were taken from.</summary>
    [Fact]
    public void ForkedGames_CountTheirOwnLands()
    {
        using var live = new TestGame();
        Lands(live, live.Bob, 7);
        var card = (Permanent)live.Place(live.Alice, Fen, ZoneType.Hand);
        var eighth = live.Place(live.Bob, "Forest", ZoneType.Hand);

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        using (child.Driver.Open())
        {
            var zones = child.Game.Services.Zones;
            zones.MoveCard(child.State.CardMap[eighth.InstanceId], ZoneType.Hand, ZoneType.Battlefield, child.State.Players[1]);
            zones.MoveCard(child.State.CardMap[card.InstanceId], ZoneType.Hand, ZoneType.Battlefield, child.State.Players[0]);
        }

        ((Permanent)child.State.CardMap[card.InstanceId]).IsTapped.Should().BeFalse();
        parent.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Hand);
        using (parent.Driver.Open())
            parent.Game.Services.Zones.MoveCard(parent.State.CardMap[card.InstanceId], ZoneType.Hand,
                ZoneType.Battlefield, parent.State.Players[0]);
        ((Permanent)parent.State.CardMap[card.InstanceId]).IsTapped.Should().BeTrue();
        card.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>A game saved with the land in hand, and a replay of it, play it to the same position.</summary>
    [Theory]
    [InlineData(Fen, 8, 2)]
    [InlineData(Fen, 7, 2)]
    [InlineData(Promenade, 0, 2)]
    [InlineData(Promenade, 0, 3)]
    public async Task PlayingIt_SurvivesSaveAndReplay(string name, int theirs, int seats)
    {
        const int seed = 6519;
        var tapped = name == Fen ? theirs < 8 : seats < 3;
        GameFacade Position()
        {
            var opponent = new Seat(Battlefield: Enumerable.Repeat("Forest", theirs).ToArray());
            var mine = new Seat(Hand: [name]);
            return (seats > 2 ? LiveTable.Create(mine, opponent, new Seat()) : LiveTable.Create(mine, opponent)).Facade;
        }

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == name);
        using var stop = new CancellationTokenSource();
        var prompts = Channel.CreateUnbounded<PromptDto>();
        using var sub = live.SubscribePrompts(p => prompts.Writer.TryWrite(p));
        await live.StartFullGameAsync(maxTurns: 2, rng: new GameRandom(seed), ct: stop.Token);
        try
        {
            var prompt = await Read(prompts.Reader);
            var played = false;
            while (!played)
            {
                GameCommand command = prompt.PlayerId == live.Alice.Id && prompt.LegalActions?.PlayableLandIds.Contains(card.InstanceId) == true
                    ? new PlayLandCommand(card.InstanceId)
                    : SnapshotReplayTests.NextCommand(live, prompt);
                played = command is PlayLandCommand { } land && land.LandInstanceId == card.InstanceId;
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            ((Permanent)card).IsTapped.Should().Be(tapped);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);

            replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == name)
                .IsTapped.Should().Be(tapped);
            StateFingerprint.Of(replay.Seats, replay.LiveStack, replay.Triggers.PendingCount)
                .Should().Be(StateFingerprint.Of(live.Seats, live.LiveStack, live.Triggers.PendingCount));
        }
        finally
        {
            await stop.CancelAsync();
        }

        static Task<PromptDto> Read(ChannelReader<PromptDto> reader) =>
            reader.ReadAsync().AsTask().WaitAsync(HangGuard.Bound);
    }

    private sealed class ConcedesWhenAsked(Action concede) : StubAgent, IPlayerAgent
    {
        public int Asked { get; private set; }

        public Task<bool> ChooseYesNoAsync(GameContext? ctx, string question, string? sourceCardName, CancellationToken ct) => Answer();

        public Task<bool> ChooseYesNoAsync(string question, BotIntent intent, CancellationToken ct) => Answer();

        private Task<bool> Answer()
        {
            Asked++;
            concede();
            return Task.FromResult(false);
        }
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(101), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static void Lands(TestGame game, Player player, int count)
    {
        for (var i = 0; i < count; i++) game.Place(player, "Forest");
    }

    private static ManaAbility Tap(ICard card, string mana) =>
        card.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(mana));
}
