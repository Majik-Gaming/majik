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
/// The ten fast lands, "This land enters tapped unless you control two or fewer other lands.", and the ten slow lands,
/// "... two or more other lands." (CR 614.1c, 614.12), built from their definitions and played by name: the threshold
/// on both sides, lands entering together, only your own lands, copies, control changes, forks, save and replay.
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("each land one below, at and one above its threshold, beside lands entering "
    + "with it, as a token copy and through save and replay, which WholeCards does not ask")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedFastAndSlowLandsInAGameTests
{
    private const string Fast = "Blackcleave Cliffs";
    private const string Slow = "Haunted Ridge";

    private static readonly (string Name, bool Fast, string FirstColour, string SecondColour)[] Lands =
    [
        (Fast, true, "B", "R"),
        ("Blooming Marsh", true, "B", "G"),
        ("Botanical Sanctum", true, "G", "U"),
        ("Concealed Courtyard", true, "W", "B"),
        ("Copperline Gorge", true, "R", "G"),
        ("Darkslick Shores", true, "U", "B"),
        ("Inspiring Vantage", true, "R", "W"),
        ("Razorverge Thicket", true, "G", "W"),
        ("Seachrome Coast", true, "W", "U"),
        ("Spirebluff Canal", true, "U", "R"),
        ("Deathcap Glade", false, "B", "G"),
        ("Deserted Beach", false, "W", "U"),
        ("Dreamroot Cascade", false, "G", "U"),
        (Slow, false, "B", "R"),
        ("Overgrown Farmland", false, "G", "W"),
        ("Rockfall Vale", false, "R", "G"),
        ("Shattered Sanctum", false, "W", "B"),
        ("Shipwreck Marsh", false, "U", "B"),
        ("Stormcarved Coast", false, "U", "R"),
        ("Sundown Pass", false, "R", "W"),
    ];

    // Other lands of every kind: basic and nonbasic, with and without a basic land type.
    private static readonly string[] Others = ["Forest", "Mutavault", "Temple Garden", "Wastes"];

    private static (string Name, bool Fast, string FirstColour, string SecondColour) Row(string name) =>
        Lands.Single(l => l.Name == name);

    // Fast: two or fewer other lands. Slow: two or more.
    private static bool Untapped(bool fast, int others) => fast ? others <= 2 : others >= 2;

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

    public static TheoryData<string, string, int> Colours()
    {
        var data = new TheoryData<string, string, int>();
        foreach (var land in Lands)
        foreach (var seats in new[] { 2, 4 })
        {
            data.Add(land.Name, land.FirstColour, seats);
            data.Add(land.Name, land.SecondColour, seats);
        }

        return data;
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public void TheNamedDeckGate_AdmitsAllTwenty(int seats) =>
        CardPlayability.RefusedIn(Lands.Select(l => l.Name).ToArray(), EmbeddedCardRepository.Shared, seats)
            .Should().BeEmpty();

    [Theory]
    [MemberData(nameof(Names))]
    public void EachIsANonbasicLand_WithTwoManaAbilities_AndOneEntryReplacement(string name)
    {
        var land = Row(name);
        using var game = new TestGame();
        var card = (Permanent)game.Place(game.Alice, name);

        card.ManaCost.Should().BeEmpty();
        card.HasSupertype(CardSupertype.Basic).Should().BeFalse();
        card.HasSupertype(CardSupertype.Legendary).Should().BeFalse();
        card.Owner.Should().BeSameAs(game.Alice);
        card.Abilities.Should().HaveCount(2).And.AllBeAssignableTo<ManaAbility>();
        game.Services.Replacements.Registered<ZoneMoveIntent>()
            .Should().ContainSingle(r => ReferenceEquals(r.EntryAbilitySource, card))
            .Which.Tag.Should().BeOfType<ConditionalEntersTappedReplacement>()
            .Which.Condition.Should().Be(new PermanentsControlled(CountedControl.You, 2,
                ObjectFilter.Is(CardType.Land), land.Fast));
    }

    /// <summary>No other land, one below, at and one above the threshold, each through a land drop: the other lands are
    /// basic and nonbasic, and the entering one is not "other".</summary>
    [Theory]
    [MemberData(nameof(NamesAtSeats))]
    public async Task EachSideOfTheThreshold_IsPlayed(string name, int seats)
    {
        foreach (var others in new[] { 0, 1, 2, 3, 4 })
        {
            (await PlayedTapped(name, seats, Others[..others]))
                .Should().Be(!Untapped(Row(name).Fast, others), $"{others} other lands are there");
        }
    }

    /// <summary>CR 605.1a — tapped it pays nothing; untapped, each colour pays once.</summary>
    [Theory]
    [MemberData(nameof(Colours))]
    public async Task EachMana_IsOneManaOfIt_AndTappedItPaysNothing(string name, string colour, int seats)
    {
        using var game = Seats(seats);
        foreach (var land in Others[..(Row(name).Fast ? 3 : 1)]) game.Place(game.Alice, land);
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
    /// opponent holding many leaves.</summary>
    [Theory]
    [InlineData(3)]
    [InlineData(4)]
    public void AnOpponentsLands_NeverCount(int seats)
    {
        using var game = Seats(seats);
        foreach (var player in game.Players.Where(p => p != game.Alice))
            foreach (var land in Others) game.Place(player, land);

        ((Permanent)game.Enter(game.Alice, Fast)).IsTapped.Should().BeFalse();
        ((Permanent)game.Enter(game.Alice, Slow)).IsTapped.Should().BeTrue("Alice has one other land");
        game.Game.Leave(game.Players[^1], LeaveReason.Conceded);
        ((Permanent)game.Enter(game.Alice, Slow)).IsTapped.Should().BeFalse("Alice now has two other lands");
        ((Permanent)game.Enter(game.Alice, Fast)).IsTapped.Should().BeTrue("Alice now has three other lands");
    }

    /// <summary>CR 614.12 — lands entering at the same time are not there yet, in either order: two fast lands beside
    /// two other lands both enter untapped, two slow lands beside one other land both enter tapped.</summary>
    [Theory]
    [MemberData(nameof(NamesAtSeats))]
    public void LandsEnteringAtTheSameTime_AreNotCounted(string name, int seats)
    {
        var fast = Row(name).Fast;
        var already = fast ? 2 : 1;
        foreach (var landFirst in new[] { false, true })
        {
            using var game = Seats(seats);
            foreach (var land in Others[..already]) game.Place(game.Alice, land);
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            var twin = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            var plains = game.Place(game.Alice, "Plains", ZoneType.Hand);
            List<ZoneMove> moving = [new(plains, ZoneType.Battlefield)];
            moving.Insert(landFirst ? 0 : 1, new ZoneMove(card, ZoneType.Battlefield));
            moving.Add(new(twin, ZoneType.Battlefield));

            using (game.Game.EnterScope()) game.Services.Zones.MoveCardsTo(moving);

            card.IsTapped.Should().Be(!fast);
            twin.IsTapped.Should().Be(!fast);
            plains.Zone.Should().Be(ZoneType.Battlefield);
        }
    }

    [Theory]
    [InlineData(Fast, 2, false)]
    [InlineData(Slow, 1, true)]
    public async Task ALandEnteringAtTheSameTime_ByTheAwaitedMove_IsNotCounted(string name, int already, bool tapped)
    {
        using var game = new TestGame();
        foreach (var land in Others[..already]) game.Place(game.Alice, land);
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var plains = game.Place(game.Alice, "Plains", ZoneType.Hand);
        var context = new ResolutionContext(game.Alice, null, game.Context(game.Alice), []);

        using (game.Game.EnterScope())
            await game.Services.Zones.MoveCardsToAsync(
                [new(plains, ZoneType.Battlefield), new(card, ZoneType.Battlefield)], context);

        card.IsTapped.Should().Be(tapped);
    }

    /// <summary>CR 614.12 — two entering together under different players are each judged for their own
    /// controller.</summary>
    [Theory]
    [InlineData(Fast)]
    [InlineData(Slow)]
    public void TwoEnteringTogether_AreEachJudgedForTheirOwnController(string name)
    {
        var fast = Row(name).Fast;
        using var game = new TestGame();
        foreach (var land in Others[..3]) game.Place(game.Alice, land);
        var mine = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var theirs = (Permanent)game.Place(game.Bob, name, ZoneType.Hand);

        using (game.Game.EnterScope())
            game.Services.Zones.MoveCardsTo(
                [new(mine, ZoneType.Battlefield, game.Alice), new(theirs, ZoneType.Battlefield, game.Bob)]);

        mine.IsTapped.Should().Be(!Untapped(fast, 3));
        theirs.IsTapped.Should().Be(!Untapped(fast, 0));
    }

    /// <summary>CR 707.2, 707.5, 614.12 — a token copy has the line and is judged by its own controller's lands, the
    /// original among the opponent's and not counted.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public void ATokenCopy_IsJudgedByItsOwnController(string name)
    {
        foreach (var others in new[] { 1, 2, 3 })
        {
            using var game = new TestGame();
            var original = (Permanent)game.Place(game.Bob, name);
            foreach (var land in Others[..others]) game.Place(game.Alice, land);

            using var scope = game.Game.EnterScope();
            var tokens = TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones);

            tokens.Should().ContainSingle().Which.IsTapped.Should().Be(!Untapped(Row(name).Fast, others));
        }
    }

    /// <summary>CR 707.2, 707.5 — the token a real copying spell makes asks for its own controller's lands.</summary>
    [Theory]
    [InlineData(Fast, 2, 2)]
    [InlineData(Fast, 4, 3)]
    [InlineData(Slow, 2, 1)]
    [InlineData(Slow, 4, 2)]
    public async Task ATokenMadeByWillOfTheTemur_IsJudgedByItsOwnController(string name, int seats, int others)
    {
        using var game = Seats(seats);
        var original = game.Place(game.Bob, name);
        foreach (var land in Others[..others]) game.Place(game.Alice, land);
        var will = game.Place(game.Alice, "Will of the Temur", ZoneType.Hand);
        game.AddMana(game.Alice, "{C}{C}{C}{C}{C}{U}");
        game.Script(game.Alice).QueueMode(0);

        (await game.CastAsync(game.Alice, will, original)).Should().BeTrue();
        await game.ResolveAsync();

        var token = game.Alice.Zones.Battlefield.GetCards().OfType<Permanent>().Single(p => p.IsToken);
        token.Name.Should().Be(name);
        token.IsTapped.Should().Be(!Untapped(Row(name).Fast, others));
    }

    /// <summary>CR 616.1, 707.2 — Vesuva's copy enters tapped by Vesuva's own words, even when the copied condition
    /// holds.</summary>
    [Theory]
    [InlineData(Fast, 1)]
    [InlineData(Slow, 3)]
    public async Task VesuvasCopy_EntersTapped_EvenWhenTheConditionHolds(string name, int others)
    {
        using var game = new TestGame();
        var original = game.Place(game.Bob, name);
        foreach (var land in Others[..others]) game.Place(game.Alice, land);
        var copy = (Permanent)game.Place(game.Alice, "Vesuva", ZoneType.Hand);
        game.Script(game.Alice).QueueFromPile(_ => original);
        game.Script(game.Alice).QueueYesNo(true);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(copy))).Should().BeTrue();

        game.Services.Effects.Compute(copy).Name.Should().Be(name);
        copy.IsTapped.Should().BeTrue();
    }

    /// <summary>CR 109.5, 614.12 — under a player who does not own it, that player's lands are counted.</summary>
    [Theory]
    [InlineData(Fast, true)]
    [InlineData(Fast, false)]
    [InlineData(Slow, true)]
    [InlineData(Slow, false)]
    public void UnderAnotherPlayersControl_ThatPlayersLandsAreCounted(string name, bool controllerHasThem)
    {
        using var game = new TestGame();
        foreach (var land in Others[..3]) game.Place(controllerHasThem ? game.Alice : game.Bob, land);

        var card = ControlledNotOwned.Put(game, owner: game.Bob, controller: game.Alice, name);

        card.IsTapped.Should().Be(!Untapped(Row(name).Fast, controllerHasThem ? 3 : 0));
    }

    /// <summary>CR 400.7 — the card that left and came back is judged again.</summary>
    [Theory]
    [InlineData(Fast)]
    [InlineData(Slow)]
    public async Task TheReturnedCard_IsJudgedAgain(string name)
    {
        var fast = Row(name).Fast;
        using var game = new TestGame();
        var card = (Permanent)await game.EnterAsync(game.Alice, name);
        card.IsTapped.Should().Be(!Untapped(fast, 0));
        foreach (var land in Others[..3]) game.Place(game.Alice, land);

        using (game.Game.EnterScope())
        {
            game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Exile);
            game.Services.Zones.MoveCard(card, ZoneType.Exile, ZoneType.Battlefield, game.Alice);
        }

        card.IsTapped.Should().Be(!Untapped(fast, 3));
    }

    /// <summary>CR 614.12, 305.7 — under Blood Moon it is a Mountain with no such line, and enters untapped where it
    /// would have entered tapped.</summary>
    [Theory]
    [InlineData(Fast, 3, false)]
    [InlineData(Fast, 3, true)]
    [InlineData(Slow, 0, false)]
    [InlineData(Slow, 0, true)]
    public async Task UnderBloodMoon_ItHasNoSuchLine(string name, int others, bool moon)
    {
        using var game = new TestGame();
        foreach (var land in Others[..others]) game.Place(game.Alice, land);
        if (moon) await game.EnterAsync(game.Bob, "Blood Moon");

        ((Permanent)await game.EnterAsync(game.Alice, name)).IsTapped.Should().Be(!moon);
    }

    /// <summary>CR 614.1, 616.1 — another effect's "enters tapped" stays when the land's own condition holds.</summary>
    [Theory]
    [InlineData(Fast, 0)]
    [InlineData(Slow, 3)]
    public async Task AnotherEffectThatTapsIt_Stays(string name, int others)
    {
        using var game = new TestGame();
        await game.EnterAsync(game.Bob, "Thalia, Heretic Cathar");
        foreach (var land in Others[..others]) game.Place(game.Alice, land);

        ((Permanent)await game.EnterAsync(game.Alice, name)).IsTapped.Should().BeTrue();
    }

    /// <summary>CR 616.1, 616.1f — with Spelunking beside the line's own "tapped", the controller chooses the order, and
    /// so the result.</summary>
    [Theory]
    [InlineData(Fast, 3)]
    [InlineData(Slow, 0)]
    public async Task AgainstSpelunking_TheControllerChoosesTheOrder(string name, int others)
    {
        var results = new List<bool>();
        foreach (var order in new[] { 0, 1 })
        {
            using var game = new TestGame();
            game.Place(game.Alice, "Spelunking");
            foreach (var land in Others[..others]) game.Place(game.Alice, land);
            var script = game.Script(game.Alice);
            script.QueueReplacementOrder(order);

            results.Add(((Permanent)await game.EnterAsync(game.Alice, name)).IsTapped);

            script.ReplacementOrdersAsked.Should().ContainSingle();
        }

        results.Should().BeEquivalentTo([false, true]);
    }

    /// <summary>A fork and a fork of the fork each count their own lands, and change nothing of the game they were
    /// taken from.</summary>
    [Theory]
    [InlineData(Fast)]
    [InlineData(Slow)]
    public void ForkedGames_CountTheirOwnLands(string name)
    {
        var fast = Row(name).Fast;
        using var live = new TestGame();
        foreach (var land in Others[..2]) live.Place(live.Alice, land);
        var card = (Permanent)live.Place(live.Alice, name, ZoneType.Hand);
        var third = live.Place(live.Alice, "Plains", ZoneType.Hand);

        var parent = Fork(live.Game);
        var child = Fork(parent.Game);
        using (child.Driver.Open())
        {
            var zones = child.Game.Services.Zones;
            zones.MoveCard(child.State.CardMap[third.InstanceId], ZoneType.Hand, ZoneType.Battlefield, child.State.Players[0]);
            zones.MoveCard(child.State.CardMap[card.InstanceId], ZoneType.Hand, ZoneType.Battlefield, child.State.Players[0]);
        }

        ((Permanent)child.State.CardMap[card.InstanceId]).IsTapped.Should().Be(!Untapped(fast, 3));
        parent.State.CardMap[card.InstanceId].Zone.Should().Be(ZoneType.Hand);
        using (parent.Driver.Open())
            parent.Game.Services.Zones.MoveCard(parent.State.CardMap[card.InstanceId], ZoneType.Hand,
                ZoneType.Battlefield, parent.State.Players[0]);
        ((Permanent)parent.State.CardMap[card.InstanceId]).IsTapped.Should().Be(!Untapped(fast, 2));
        card.Zone.Should().Be(ZoneType.Hand);
    }

    /// <summary>A game saved with the land in hand, and a replay of it, play it to the same position.</summary>
    [Theory]
    [MemberData(nameof(Names))]
    public async Task PlayingIt_SurvivesSaveAndReplay(string name)
    {
        foreach (var others in new[] { 1, 3 }) await PlaySaveAndReplay(name, others);
    }

    private static async Task PlaySaveAndReplay(string name, int others)
    {
        const int seed = 6614;
        var battlefield = Enumerable.Repeat("Forest", others).ToArray();
        var tapped = !Untapped(Row(name).Fast, others);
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
