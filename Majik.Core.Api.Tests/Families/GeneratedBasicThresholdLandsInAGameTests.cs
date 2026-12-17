using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.Api.Tests.NodePilot;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Domain.DomainEvents;
using Majik.Core.Effects;
using Majik.Core.Game;
using Majik.Core.Players.Agents;
using Majik.Core.Random;
using Majik.Core.Services;
using Majik.Core.Simulation;
using Majik.Core.Targeting;
using Majik.Core.Tokens;
using Majik.Core.ValueObjects;
using Majik.Core.Zones;
using Majik.TestSupport;
using Xunit;

namespace Majik.Core.Api.Tests.Families;

/// <summary>
/// #6425 — the five lands whose only line is "This land enters tapped unless you control two or more basic lands."
/// (CR 614.1d, 614.12), played by name: the deck gate, their two intrinsic mana abilities (CR 305.6), and the cases
/// where the moment of the count, what is counted or another replacement could give the wrong answer. Both sides of
/// the number, snow basics, Wastes, opponents and control changes are played for every battle land by
/// <see cref="LandCountEntersTappedLinesInAGameTests"/>.
/// </summary>
[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedBasicThresholdLandsInAGameTests
{
    private const string Fen = "Vernal Fen";

    private static readonly (string Name, string First, string Second)[] Lands =
    [
        ("Eclipsed Steppe", "W", "B"),
        ("Radiant Summit", "R", "W"),
        ("Scorched Geyser", "U", "R"),
        ("Sodden Verdure", "G", "U"),
        (Fen, "B", "G"),
    ];

    public static TheoryData<string> Names() => new(Lands.Select(l => l.Name));

    public static TheoryData<string, string> Colours()
    {
        var data = new TheoryData<string, string>();
        foreach (var (name, first, second) in Lands)
        {
            data.Add(name, first);
            data.Add(name, second);
        }

        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void TheNamedDeckGate_AdmitsAllFive(int seats) =>
        CardPlayability.RefusedIn(Lands.Select(l => l.Name).ToArray(), EmbeddedCardRepository.Shared, seats)
            .Should().BeEmpty();

    [Theory]
    [MemberData(nameof(Names))]
    public void EachHasOneEntryReplacement_WithItsPrintedNumber(string name)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);

        card.ManaCost.Should().BeEmpty();
        card.HasSupertype(Majik.Core.Cards.Types.CardSupertype.Basic).Should().BeFalse("a basic land type is not Basic");
        card.Abilities.OfType<ManaAbility>().Should().HaveCount(2);
        game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Should().ContainSingle(r => ReferenceEquals(r.EntryAbilitySource, card))
            .Which.Tag.Should().BeOfType<ConditionalEntersTappedReplacement>()
            .Which.Condition.Should().Be(new PermanentsControlled(CountedControl.You, 2,
                ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Land)
                & ObjectFilter.Is(Majik.Core.Cards.Types.CardSupertype.Basic)));
    }

    /// <summary>CR 305.6, 605.1a — tapped it pays nothing; untapped, each of its two land types pays once.</summary>
    [Theory]
    [MemberData(nameof(Colours))]
    public async Task EachIntrinsicMode_IsOneManaOfIt_AndTappedItPaysNothing(string name, string colour)
    {
        using var game = new TestGame();
        var tapped = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(tapped))).Should().BeTrue();
        tapped.IsTapped.Should().BeTrue();
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tapped, Tap(tapped, colour)));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("{T} cannot be paid by a tapped permanent (CR 107.5)");

        tapped.Untap();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(tapped, Tap(tapped, colour)))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(colour)));
    }

    /// <summary>One basic land and a nonbasic dual with basic land types is one basic land (CR 205.4c, 305.6); a
    /// snow basic is the second.</summary>
    [Theory]
    [InlineData("Temple Garden", true)]
    [InlineData("Snow-Covered Island", false)]
    public async Task VernalFen_CountsTheBasicSupertype_NotTheLandTypes(string second, bool tapped)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, second);

        var card = (Permanent)await game.EnterAsync(game.Alice, Fen);

        card.IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 614.12 — basic lands entering at the same time are not there yet, in either order of the move.</summary>
    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, true)]
    [InlineData(1, false, true)]
    [InlineData(2, false, false)]
    public void BasicsEnteringAtTheSameTime_AreNotCounted(int already, bool landFirst, bool tapped)
    {
        using var game = new TestGame();
        for (var i = 0; i < already; i++) game.Place(game.Alice, "Mountain");
        var card = (Permanent)game.Place(game.Alice, Fen, ZoneType.Hand);
        var basics = new[] { "Forest", "Swamp" }.Select(n => game.Place(game.Alice, n, ZoneType.Hand)).ToList();
        var moving = basics.Select(b => new ZoneMove(b, ZoneType.Battlefield)).ToList();
        moving.Insert(landFirst ? 0 : moving.Count, new ZoneMove(card, ZoneType.Battlefield));

        using (game.Game.EnterScope()) game.Services.Zones.MoveCardsTo(moving);

        card.IsTapped.Should().Be(tapped);
    }

    [Fact]
    public async Task BasicsEnteringAtTheSameTime_ByTheAwaitedMove_AreNotCounted()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Fen, ZoneType.Hand);
        var forest = game.Place(game.Alice, "Forest", ZoneType.Hand);
        var swamp = game.Place(game.Alice, "Swamp", ZoneType.Hand);
        var context = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(forest, ZoneType.Battlefield), new(swamp, ZoneType.Battlefield), new(card, ZoneType.Battlefield)],
                context);

        card.IsTapped.Should().BeTrue();
        forest.Zone.Should().Be(ZoneType.Battlefield);
    }

    /// <summary>CR 707.2, 614.12 — a token copy has the line and is judged by its own controller's basic lands.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void ATokenCopy_IsJudgedByItsOwnController(int basics, bool tapped)
    {
        using var game = new TestGame();
        var original = (Permanent)game.Place(game.Bob, Fen);
        game.Place(game.Bob, "Forest");
        game.Place(game.Bob, "Swamp");
        for (var i = 0; i < basics; i++) game.Place(game.Alice, "Forest");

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
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Swamp");

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        card.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 800.4a — a borrowed basic land leaves with its owner, and counts no longer.</summary>
    [Fact]
    public void ABorrowedBasic_LeavesWithItsOwner()
    {
        using var game = new TestGame(carol: new TestSeat());
        game.Place(game.Alice, "Forest");
        ControlledNotOwned.Put(game, owner: game.Carol, controller: game.Alice, "Swamp");
        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().BeFalse("Alice controls two basic lands");

        game.Game.Leave(game.Carol, LeaveReason.Conceded);

        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().BeTrue();
    }

    /// <summary>CR 614.1, 616.1 — another effect's "enters tapped" stays when the land's own condition holds.</summary>
    [Fact]
    public async Task AnotherEffectThatTapsIt_Stays()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Swamp");

        var card = (Permanent)await game.EnterAsync(game.Alice, Fen);

        card.IsTapped.Should().BeTrue();
    }

    /// <summary>A fork and a fork of the fork each count their own lands, and change nothing of the game they were
    /// taken from.</summary>
    [Fact]
    public void ForkedGames_CountTheirOwnLands()
    {
        using var live = new TestGame();
        live.Place(live.Alice, "Forest");
        var card = (Permanent)live.Place(live.Alice, Fen, ZoneType.Hand);
        var second = live.Place(live.Alice, "Swamp", ZoneType.Hand);

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        using (child.Driver.Open())
        {
            var zones = child.Game.Services.Zones;
            zones.MoveCard(child.State.CardMap[second.InstanceId], ZoneType.Hand, ZoneType.Battlefield, child.State.Players[0]);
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
    [InlineData(1)]
    [InlineData(2)]
    public async Task PlayingIt_SurvivesSaveAndReplay(int basics)
    {
        const int seed = 6425;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [Fen], Battlefield: Enumerable.Repeat("Forest", basics).ToArray()), new Seat()).Facade;

        using var ids = DeterministicIdScope.Push(new DeterministicIdSource(seed));
        using var live = Position();
        var card = live.Alice.Zones.Hand.GetCards().Single(c => c.Name == Fen);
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

            ((Permanent)card).IsTapped.Should().Be(basics < 2);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);

            replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == Fen)
                .IsTapped.Should().Be(basics < 2);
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

    /// <summary>CR 613.1d, 613.4 — each land is read as it is now: one that has lost the basic supertype is not a
    /// basic land, and one that is also a creature still is.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void ALandIsCountedByWhatItIsNow(bool animated, bool tapped)
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        var second = (Permanent)game.Place(game.Alice, "Forest");
        using (game.Game.EnterScope())
            game.Services.Effects.Register(animated
                ? TypeEffects.AddType(second, Majik.Core.Cards.Types.CardType.Creature)
                : TypeEffects.RemoveSupertype(second, Majik.Core.Cards.Types.CardSupertype.Basic));

        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 109.5, 614.12 — under a player who does not own it, that player's basic lands are counted.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnderAnotherPlayersControl_ThatPlayersBasicsAreCounted(bool controllerHasThem)
    {
        using var game = new TestGame();
        var holder = controllerHasThem ? game.Alice : game.Bob;
        game.Place(holder, "Forest");
        game.Place(holder, "Swamp");

        var card = ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, Fen);

        card.IsTapped.Should().Be(!controllerHasThem);
    }

    /// <summary>CR 614.12 — lands entering together under different players are each judged for their own
    /// controller.</summary>
    [Fact]
    public void LandsEnteringTogether_AreEachJudgedForTheirOwnController()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Swamp");
        var mine = (Permanent)game.Place(game.Alice, Fen, ZoneType.Hand);
        var theirs = (Permanent)game.Place(game.Bob, Fen, ZoneType.Hand);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(
                [new(mine, ZoneType.Battlefield, game.Alice), new(theirs, ZoneType.Battlefield, game.Bob)]);

        mine.IsTapped.Should().BeFalse();
        theirs.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 614.1 — an effect that puts it onto the battlefield tapped: the condition holding does not untap
    /// it.</summary>
    [Fact]
    public void PutOntoTheBattlefieldTapped_ItStaysTapped()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Forest");
        game.Place(game.Alice, "Swamp");
        var card = (Permanent)game.Place(game.Alice, Fen, ZoneType.Hand);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo([new(card, ZoneType.Battlefield, game.Alice, EntersTapped: true)]);

        card.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 616.1 — with Spelunking ("lands you control enter untapped") beside an effect that taps the land,
    /// its own or Thalia's, the land's controller chooses the order, and so the result.</summary>
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 2)]
    public async Task AgainstSpelunking_TheControllerChoosesTheOrder(bool thalia, int basics)
    {
        var results = new List<bool>();
        foreach (var order in new[] { 0, 1 })
        {
            using var game = new TestGame();
            if (thalia) await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");
            game.Place(game.Alice, "Spelunking");
            for (var i = 0; i < basics; i++) game.Place(game.Alice, "Forest");
            var script = game.Script(game.Alice);
            script.QueueReplacementOrder(order);

            results.Add(((Permanent)await game.EnterAsync(game.Alice, Fen)).IsTapped);

            script.ReplacementOrdersAsked.Should().ContainSingle();
        }

        results.Should().BeEquivalentTo([false, true]);
    }

    /// <summary>CR 614.12, 305.7 — the line is read on the land as it would exist on the battlefield: under Blood Moon
    /// it is a Mountain with no such line, and enters untapped with no basic land there.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task UnderBloodMoon_ItHasNoSuchLine(bool moon, bool tapped)
    {
        using var game = new TestGame();
        if (moon) await game.EnterAsync(game.Bob, "Blood Moon");

        ((Permanent)await game.EnterAsync(game.Alice, Fen)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 305.7, 205.4b — Blood Moon gives a nonbasic land a basic land type and not the basic supertype:
    /// the two it changes are still not basic lands.</summary>
    [Fact]
    public async Task ANonbasicLandMadeAMountain_IsStillNotBasic()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Temple Garden");
        game.Place(game.Alice, "Darksteel Citadel");
        await game.EnterAsync(game.Bob, "Blood Moon");
        var basics = new PermanentsControlled(CountedControl.You, 1,
            ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Land) & ObjectFilter.Is(Majik.Core.Cards.Types.CardSupertype.Basic));
        var card = game.Place(game.Alice, Fen, ZoneType.Hand);

        basics.Holds(game.Alice, card).Should().BeFalse();
        game.Place(game.Alice, "Forest");
        basics.Holds(game.Alice, card).Should().BeTrue();
    }

    /// <summary>"N or fewer" of the same condition, on both sides of its number and at none: the form the fast lands
    /// will use.</summary>
    [Theory]
    [InlineData(0, 2, false)]
    [InlineData(2, 2, false)]
    [InlineData(3, 2, true)]
    [InlineData(0, 0, false)]
    [InlineData(1, 0, true)]
    public void OrFewer_IsJudgedOnBothSidesOfItsNumber(int lands, int number, bool tapped)
    {
        using var game = new TestGame();
        for (var i = 0; i < lands; i++) game.Place(game.Alice, "Forest");
        for (var i = 0; i < 4; i++) game.Place(game.Bob, "Forest");
        var card = (Permanent)game.Place(game.Alice, "Darksteel Citadel", ZoneType.Hand);
        game.Services.Replacements.Register(new ConditionalEntersTappedReplacement(card, new PermanentsControlled(
            CountedControl.You, number, ObjectFilter.Is(Majik.Core.Cards.Types.CardType.Land), AtMost: true)));

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);

        card.IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 707.2, 613.1a — a nonbasic land that is now a copy of a basic land is a basic land.</summary>
    [Fact]
    public void ALandThatIsACopyOfABasicLand_IsCounted()
    {
        using var game = new TestGame();
        var forest = (Permanent)game.Place(game.Alice, "Forest");
        var second = (Permanent)game.Place(game.Alice, "Darksteel Citadel");
        using (game.Game.EnterScope())
            CopyEffects.RegisterCopy(game.Services.Effects, second, forest);

        ((Permanent)game.Enter(game.Alice, Fen)).IsTapped.Should().BeFalse();
    }

    /// <summary>The plan's bound: 100 lands enter together beside 100 lands that are not basic, each by one count of
    /// its controller's board, with no prompt, stack object or tap event.</summary>
    [Theory]
    [InlineData(1, true)]
    [InlineData(2, false)]
    public void AHundredEntries_AskNothingAndUseNoStack(int basics, bool tapped)
    {
        using var game = new TestGame();
        for (var i = 0; i < 100; i++) game.Place(game.Alice, "Darksteel Citadel");
        for (var i = 0; i < basics; i++) game.Place(game.Alice, "Forest");
        var lands = Enumerable.Range(0, 100)
            .Select(_ => (Permanent)game.Place(game.Alice, Fen, ZoneType.Hand)).ToArray();
        var tappedEvents = game.Record<PermanentTappedEvent>();
        var stacked = game.Record<StackObjectAddedEvent>();

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(lands.Select(l => new ZoneMove(l, ZoneType.Battlefield)).ToList());

        lands.Should().OnlyContain(l => l.Zone == ZoneType.Battlefield && l.IsTapped == tapped);
        tappedEvents.Should().BeEmpty();
        stacked.Should().BeEmpty();
    }

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(101), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static ManaAbility Tap(ICard card, string mana) =>
        card.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(mana));
}
