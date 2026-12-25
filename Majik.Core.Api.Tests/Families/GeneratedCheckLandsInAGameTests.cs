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
using Majik.Core.Cards.Types;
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
/// The ten check lands, "This land enters tapped unless you control a [type] or a [type]." (CR 614.1c, 614.12), built
/// from their definitions and played by name: both answers of the line, what counts and when, copies, control changes,
/// forks, save and replay.
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each land on both answers of its entry condition, beside a land entering with it, "
    + "as a token copy and through save and replay, which WholeCards does not ask")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedCheckLandsInAGameTests
{
    private const string Retreat = "Clifftop Retreat";

    private static readonly (string Name, CardSubtype First, CardSubtype Second, string FirstColour, string SecondColour)[] Lands =
    [
        ("Glacial Fortress", CardSubtype.Plains, CardSubtype.Island, "W", "U"),
        ("Drowned Catacomb", CardSubtype.Island, CardSubtype.Swamp, "U", "B"),
        ("Dragonskull Summit", CardSubtype.Swamp, CardSubtype.Mountain, "B", "R"),
        ("Rootbound Crag", CardSubtype.Mountain, CardSubtype.Forest, "R", "G"),
        ("Sunpetal Grove", CardSubtype.Forest, CardSubtype.Plains, "G", "W"),
        ("Isolated Chapel", CardSubtype.Plains, CardSubtype.Swamp, "W", "B"),
        (Retreat, CardSubtype.Mountain, CardSubtype.Plains, "R", "W"),
        ("Hinterland Harbor", CardSubtype.Forest, CardSubtype.Island, "G", "U"),
        ("Sulfur Falls", CardSubtype.Island, CardSubtype.Mountain, "U", "R"),
        ("Woodland Cemetery", CardSubtype.Swamp, CardSubtype.Forest, "B", "G"),
    ];

    // A nonbasic land with each basic land type (CR 205.3i).
    private static readonly Dictionary<CardSubtype, string> Nonbasic = new()
    {
        [CardSubtype.Plains] = "Temple Garden",
        [CardSubtype.Island] = "Breeding Pool",
        [CardSubtype.Swamp] = "Blood Crypt",
        [CardSubtype.Mountain] = "Stomping Ground",
        [CardSubtype.Forest] = "Overgrown Tomb",
    };

    public static TheoryData<string> Names() => new(Lands.Select(l => l.Name));

    public static TheoryData<string, int> NamesAtSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var land in Lands)
        {
            data.Add(land.Name, 2);
            data.Add(land.Name, 4);
        }

        return data;
    }

    public static TheoryData<string, string> Colours()
    {
        var data = new TheoryData<string, string>();
        foreach (var land in Lands)
        {
            data.Add(land.Name, land.FirstColour);
            data.Add(land.Name, land.SecondColour);
        }

        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheNamedDeckGate_AdmitsAllTen(int seats) =>
        CardPlayability.RefusedIn(Lands.Select(l => l.Name).ToArray(), EmbeddedCardRepository.Shared, seats)
            .Should().BeEmpty();

    [Theory]
    [MemberData(nameof(Names))]
    public void EachHasOneEntryReplacement_WithItsTwoTypes_InThePrintedOrder(string name)
    {
        var (_, first, second, _, _) = Lands.Single(l => l.Name == name);
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);

        card.ManaCost.Should().BeEmpty();
        card.HasSupertype(CardSupertype.Basic).Should().BeFalse();
        card.Abilities.OfType<ManaAbility>().Should().HaveCount(2);
        game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Should().ContainSingle(r => ReferenceEquals(r.EntryAbilitySource, card))
            .Which.Tag.Should().BeOfType<ConditionalEntersTappedReplacement>()
            .Which.Condition.Should().Be(new PermanentsControlled(CountedControl.You, 1,
                ObjectFilter.Is(first) | ObjectFilter.Is(second)));
    }

    /// <summary>Tapped with nothing of either type, untapped with a basic or a nonbasic land of either; each game is
    /// played through a land drop.</summary>
    [Theory]
    [MemberData(nameof(NamesAtSeats))]
    public async Task EachSideOfTheLine_IsPlayed(string name, int seats)
    {
        var (_, first, second, _, _) = Lands.Single(l => l.Name == name);
        var other = Nonbasic.Keys.Where(t => t != first && t != second).ToArray();
        (await PlayedTapped(name, seats, [])).Should().BeTrue("there is no land");
        (await PlayedTapped(name, seats, ["Wastes", "Mutavault"])).Should().BeTrue("neither has a basic land type");
        (await PlayedTapped(name, seats, [.. other.Select(t => t.ToString())])).Should().BeTrue("none is a named type");
        foreach (var type in new[] { first, second })
        {
            (await PlayedTapped(name, seats, [type.ToString()])).Should().BeFalse($"a {type} is there");
            (await PlayedTapped(name, seats, [Nonbasic[type]])).Should().BeFalse($"{Nonbasic[type]} is a {type}");
        }
    }

    /// <summary>CR 605.1a — tapped it pays nothing; untapped, each colour pays once.</summary>
    [Theory]
    [MemberData(nameof(Colours))]
    public async Task EachMana_IsOneManaOfIt_AndTappedItPaysNothing(string name, string colour)
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
        card.IsTapped.Should().BeTrue();
        await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Tap(card, colour)));
        game.Alice.ManaPool.IsEmpty.Should().BeTrue("{T} cannot be paid by a tapped permanent (CR 107.5)");

        card.Untap();
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card, Tap(card, colour)))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse(colour)));
    }

    /// <summary>CR 109.5, 800.4a — only its controller's lands count, at three and four seats, before and after an
    /// opponent holding the named type leaves.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void AnOpponentsLands_NeverCount(int seats)
    {
        using var game = Seats(seats);
        foreach (var player in game.Players.Where(p => p != game.Alice)) game.Place(player, "Mountain");

        ((Permanent)game.Enter(game.Alice, Retreat)).IsTapped.Should().BeTrue();
        game.Game.Leave(game.Players[^1], LeaveReason.Conceded);
        ((Permanent)game.Enter(game.Alice, Retreat)).IsTapped.Should().BeTrue();
        game.Place(game.Alice, "Plains");
        ((Permanent)game.Enter(game.Alice, Retreat)).IsTapped.Should().BeFalse();
    }

    /// <summary>CR 614.12 — a land of a named type entering at the same time is not there yet, in either order; two
    /// check lands entering together do not count each other.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void LandsEnteringAtTheSameTime_AreNotCounted(string name)
    {
        var (_, first, _, _, _) = Lands.Single(l => l.Name == name);
        foreach (var landFirst in new[] { false, true })
        {
            using var game = new TestGame();
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            var twin = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            var named = game.Place(game.Alice, first.ToString(), ZoneType.Hand);
            List<ZoneMove> moving = [new(named, ZoneType.Battlefield)];
            moving.Insert(landFirst ? 0 : 1, new ZoneMove(card, ZoneType.Battlefield));
            moving.Add(new(twin, ZoneType.Battlefield));

            using (game.Game.EnterScope()) game.Services.Zones.MoveCardsTo(moving);

            card.IsTapped.Should().BeTrue();
            twin.IsTapped.Should().BeTrue();
            named.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    [Fact]
    public async Task ALandEnteringAtTheSameTime_ByTheAwaitedMove_IsNotCounted()
    {
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, Retreat, ZoneType.Hand);
        var mountain = game.Place(game.Alice, "Mountain", ZoneType.Hand);
        var context = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(mountain, ZoneType.Battlefield), new(card, ZoneType.Battlefield)], context);

        card.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 614.12 — two check lands entering together under different players are each judged for their
    /// own controller.</summary>
    [Fact]
    public void TwoEnteringTogether_AreEachJudgedForTheirOwnController()
    {
        using var game = new TestGame();
        game.Place(game.Alice, "Plains");
        var mine = (Permanent)game.Place(game.Alice, Retreat, ZoneType.Hand);
        var theirs = (Permanent)game.Place(game.Bob, Retreat, ZoneType.Hand);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(
                [new(mine, ZoneType.Battlefield, game.Alice), new(theirs, ZoneType.Battlefield, game.Bob)]);

        mine.IsTapped.Should().BeFalse();
        theirs.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 707.2, 707.5, 614.12 — a token copy has the line and is judged by its own controller's lands.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void ATokenCopy_IsJudgedByItsOwnController(string name)
    {
        var (_, first, second, _, _) = Lands.Single(l => l.Name == name);
        foreach (var has in new[] { false, true })
        {
            using var game = new TestGame();
            game.Place(game.Bob, first.ToString());
            var original = (Permanent)game.Place(game.Bob, name);
            if (has) game.Place(game.Alice, second.ToString());

            using var scope = game.Game.EnterScope();
            var tokens = TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones);

            tokens.Should().ContainSingle().Which.IsTapped.Should().Be(!has);
        }
    }

    /// <summary>CR 707.2, 707.5 — the token a real copying spell makes is a creature too, and still asks for its own
    /// controller's lands, not those of the copied land's controller.</summary>
    [Theory]
    [InlineData(2, null, true)]
    [InlineData(4, "Wastes", true)]
    [InlineData(2, "Mountain", false)]
    [InlineData(4, "Plains", false)]
    public async Task ATokenMadeByWillOfTheTemur_IsJudgedByItsOwnController(int seats, string? mine, bool tapped)
    {
        using var game = Seats(seats);
        game.Place(game.Bob, "Mountain");
        var original = game.Place(game.Bob, Retreat);
        if (mine is not null) game.Place(game.Alice, mine);
        var will = game.Place(game.Alice, "Will of the Temur", ZoneType.Hand);
        game.AddMana(game.Alice, "{C}{C}{C}{C}{C}{U}");
        game.Script(game.Alice).QueueMode(0);

        (await game.CastAsync(game.Alice, will, original)).Should().BeTrue();
        await game.ResolveAsync();

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        token.Name.Should().Be(Retreat);
        token.IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 305.6, 305.7, 613.1d — types are read as they are now: an effect gives a land the named type or takes
    /// it away, and the entering land is never its own answer (CR 614.12).</summary>
    [Theory]
    [InlineData("Leyline of the Guildpact", null, true)]
    [InlineData("Leyline of the Guildpact", "Wastes", false)]
    [InlineData("Harbinger of the Seas", null, false)]
    [InlineData("Sea's Claim", "Plains", true)]
    public async Task ChangedLandTypes_AreReadAsTheyAreNow(string changer, string? mine, bool tapped)
    {
        using var game = new TestGame();
        var land = mine is null ? null : game.Place(game.Alice, mine);
        if (changer == "Sea's Claim")
        {
            game.AddMana(game.Alice, "{U}");
            (await game.CastAsync(game.Alice, game.Place(game.Alice, changer, ZoneType.Hand), land!)).Should().BeTrue();
            await game.ResolveAsync();
        }
        else await game.EnterAsync(game.Alice, changer);

        ((Permanent)await game.EnterAsync(game.Alice, Retreat)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 109.5, 614.12 — under a player who does not own it, that player's lands are counted.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void UnderAnotherPlayersControl_ThatPlayersLandsAreCounted(bool controllerHasOne)
    {
        using var game = new TestGame();
        game.Place(controllerHasOne ? game.Alice : game.Bob, "Mountain");

        var card = ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, Retreat);

        card.IsTapped.Should().Be(!controllerHasOne);
    }

    /// <summary>CR 400.7 — the card that left and came back is judged again.</summary>
    [Fact]
    public async Task TheReturnedCard_IsJudgedAgain()
    {
        using var game = new TestGame();
        var card = (Permanent)await game.EnterAsync(game.Alice, Retreat);
        card.IsTapped.Should().BeTrue();
        game.Place(game.Alice, "Mountain");

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        card.IsTapped.Should().BeFalse();
    }

    /// <summary>CR 614.12, 305.7 — under Blood Moon it is a Mountain with no such line, and enters untapped.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task UnderBloodMoon_ItHasNoSuchLine(bool moon, bool tapped)
    {
        using var game = new TestGame();
        if (moon) await game.EnterAsync(game.Bob, "Blood Moon");

        ((Permanent)await game.EnterAsync(game.Alice, Retreat)).IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 614.1, 616.1 — another effect's "enters tapped" stays when the land's own condition holds.</summary>
    [Fact]
    public async Task AnotherEffectThatTapsIt_Stays()
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");
        game.Place(game.Alice, "Mountain");

        ((Permanent)await game.EnterAsync(game.Alice, Retreat)).IsTapped.Should().BeTrue();
    }

    /// <summary>CR 616.1, 616.1f — with Spelunking beside the line's own "tapped", the controller chooses the order, and
    /// so the result.</summary>
    [Fact]
    public async Task AgainstSpelunking_TheControllerChoosesTheOrder()
    {
        var results = new List<bool>();
        foreach (var order in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Spelunking");
            var script = game.Script(game.Alice);
            script.QueueReplacementOrder(order);

            results.Add(((Permanent)await game.EnterAsync(game.Alice, Retreat)).IsTapped);

            script.ReplacementOrdersAsked.Should().ContainSingle();
        }

        results.Should().BeEquivalentTo([false, true]);
    }

    /// <summary>A fork and a fork of the fork each count their own lands, and change nothing of the game they were
    /// taken from.</summary>
    [Fact]
    public void ForkedGames_CountTheirOwnLands()
    {
        using var live = new TestGame();
        var card = (Permanent)live.Place(live.Alice, Retreat, ZoneType.Hand);
        var mountain = live.Place(live.Alice, "Mountain", ZoneType.Hand);

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        using (child.Driver.Open())
        {
            var zones = child.Game.Services.Zones;
            zones.MoveCard(child.State.CardMap[mountain.InstanceId], ZoneType.Hand, ZoneType.Battlefield, child.State.Players[0]);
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
    [MemberData(nameof(Names))]
    public async Task PlayingIt_SurvivesSaveAndReplay(string name)
    {
        var (_, first, _, _, _) = Lands.Single(l => l.Name == name);
        foreach (var with in new[] { false, true }) await PlaySaveAndReplay(name, with ? [first.ToString()] : []);
    }

    private static async Task PlaySaveAndReplay(string name, string[] battlefield)
    {
        const int seed = 6614;
        var withNamed = battlefield.Length > 0;
        GameFacade Position() => LiveTable.Create(
            new Seat(Hand: [name], Battlefield: battlefield), new Seat()).Facade;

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

            ((Permanent)card).IsTapped.Should().Be(!withNamed);
            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);

            replay.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(c => c.Name == name)
                .IsTapped.Should().Be(!withNamed);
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

    /// <summary>The plan's bound: the check as a land enters allocates nothing.</summary>
    [Fact]
    public void TheCheckItself_AllocatesNothing()
    {
        using var game = Seats(4);
        game.Place(game.Alice, "Wastes");
        game.Place(game.Alice, "Plains");
        var card = (Permanent)game.Place(game.Alice, Retreat, ZoneType.Hand);
        var replacement = game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Single(r => ReferenceEquals(r.EntryAbilitySource, card));
        var move = new ZoneMoveIntent(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        var unchanged = 0;

        var bytes = AllocationMeasurement.MinimumBytes(() =>
        {
            for (var i = 0; i < 1_000; i++)
                if (ReferenceEquals(replacement.Preview(move, []), move)) unchanged++;
        });

        unchanged.Should().Be(6_000);
        bytes.Should().Be(0);
    }

    private static async Task<bool> PlayedTapped(string name, int seats, string[] lands)
    {
        using var game = Seats(seats);
        foreach (var land in lands) game.Place(game.Alice, land);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
        return card.IsTapped;
    }

    private static TestGame Seats(int seats) => seats switch
    {
        2 => new TestGame(),
        3 => new TestGame(carol: new TestSeat()),
        _ => new TestGame(carol: new TestSeat(), dave: new TestSeat()),
    };

    private static SandboxGame Fork(Majik.Core.Game.Game game) =>
        SandboxGame.From(game.Players, new GameRandom(101), _ => new ScriptedAgent { PlainAnswers = true },
            game.Services.Stack, game.Services.TurnState, EmbeddedCardRepository.Shared);

    private static ManaAbility Tap(ICard card, string mana) =>
        card.Abilities.OfType<ManaAbility>().Single(a => a.ManaGenerated == ManaCost.Parse(mana));
}
