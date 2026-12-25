using Majik.Core.Effects;
using System.Text.Json;
using System.Threading.Channels;
using FluentAssertions;
using Majik.Core.Abilities;
using Majik.Core.Api.Commands;
using Majik.Core.Api.Dtos;
using Majik.Core.Api.Tests.DeckCardBehaviour;
using Majik.Core.CardData;
using Majik.Core.Cards;
using Majik.Core.Cards.Types;
using Majik.Core.Game;
using Majik.Core.Keywords;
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
/// The ten surveil lands and the cards whose entry scries or surveils, built from their definitions and played by name at
/// two and four seats (CR 603.6a, 603.5, 701.22, 701.25, 305.6, 305.7, 614.12).
/// </summary>
[Majik.Core.Api.Tests.WholeCards.OwnCardRows("short and empty libraries, the source gone or stolen, replacements of the "
    + "surveilled card, Blood Moon, searches for either basic type, copies, forks, save and replay and the bot")]
[Trait("Category", "DeckCardBehaviour")]
public sealed class GeneratedScryAndSurveilTriggersInAGameTests
{
    // The land, its two basic types (CR 205.3i).
    private static readonly (string Name, string A, string B)[] Lands =
    [
        ("Underground Mortuary", "Swamp", "Forest"), ("Lush Portico", "Forest", "Plains"),
        ("Meticulous Archive", "Plains", "Island"), ("Shadowy Backstreet", "Plains", "Swamp"),
        ("Thundering Falls", "Island", "Mountain"), ("Elegant Parlor", "Mountain", "Plains"),
        ("Commercial District", "Mountain", "Forest"), ("Hedge Maze", "Forest", "Island"),
        ("Raucous Theater", "Swamp", "Mountain"), ("Undercity Sewers", "Island", "Swamp"),
    ];

    private static readonly Dictionary<string, string> Colour = new(StringComparer.Ordinal)
    {
        ["Plains"] = "W", ["Island"] = "U", ["Swamp"] = "B", ["Mountain"] = "R", ["Forest"] = "G",
    };

    // A land that sacrifices itself to search for the basic type.
    private static readonly Dictionary<string, string> Fetch = new(StringComparer.Ordinal)
    {
        ["Plains"] = "Flooded Strand", ["Island"] = "Flooded Strand", ["Swamp"] = "Polluted Delta",
        ["Mountain"] = "Wooded Foothills", ["Forest"] = "Wooded Foothills",
    };

    public static TheoryData<string> LandNames() => [.. Lands.Select(l => l.Name)];

    public static TheoryData<string, int> LandsAtSeats()
    {
        var data = new TheoryData<string, int>();
        foreach (var land in Lands)
        {
            data.Add(land.Name, 2);
            data.Add(land.Name, 4);
        }

        return data;
    }

    /// <summary>CR 603.6a, 701.25 — played, it is tapped and triggers once; the card stays or goes; an empty library loses
    /// nobody; only its controller's library is looked at.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task PlayingIt_SurveilsOnce_AndTheCardStaysOrGoes(string name, int seats)
    {
        foreach (var (library, bin) in new[] { (0, false), (1, false), (1, true), (3, true) })
        {
            using var game = Seats(seats);
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            for (var i = 0; i < library; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
            game.Place(game.Bob, "Grizzly Bears", ZoneType.Library);
            var top = game.Alice.Zones.Library.GetCards().FirstOrDefault();
            if (top is not null)
                game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision(bin ? [top] : [], bin ? [] : [top]));

            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
            card.IsTapped.Should().BeTrue();
            await game.ResolveAsync();

            game.Alice.HasLost.Should().BeFalse("surveil never draws");
            game.Alice.Zones.Graveyard.GetCards().Should().HaveCount(bin ? 1 : 0);
            game.Alice.Zones.Library.GetCards().Should().HaveCount(library - (bin ? 1 : 0));
            if (top is not null) top.Zone.Should().Be(bin ? ZoneType.Graveyard : ZoneType.Library);
            game.Bob.Zones.Library.GetCards().Should().HaveCount(1);
            game.Services.Stack.GetAll().Should().BeEmpty();
        }
    }

    /// <summary>CR 113.7a, 603.3a — the land has left, or another player has taken it, before the trigger resolves: it
    /// still surveils, for the player who controlled it as it triggered.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task TheSourceGoneOrStolen_TheTriggerStillSurveilsForItsController(string name, int seats)
    {
        foreach (var stolen in new[] { false, true })
        {
            using var game = Seats(seats);
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            var top = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
            var theirs = game.Place(game.Bob, "Grizzly Bears", ZoneType.Library);
            game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([top], []));
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();

            using (game.Game.EnterScope())
            {
                if (stolen) card.ChangeController(game.Bob);
                else game.Services.Zones.MoveCard(card, ZoneType.Battlefield, ZoneType.Hand);
            }

            await game.ResolveAsync();

            top.Zone.Should().Be(ZoneType.Graveyard);
            theirs.Zone.Should().Be(ZoneType.Library);
        }
    }

    /// <summary>CR 305.6 — each basic type it has gives its mana, and a search for either type finds it.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task ItHasBothTypes_TheirMana_AndASearchForEitherFindsIt(string name, int seats)
    {
        var (_, a, b) = Lands.Single(l => l.Name == name);
        foreach (var type in new[] { a, b })
        {
            var t = Table(seats, new Seat(Hand: [], Battlefield: [Fetch[type]], Library: [name, "Wastes"]));
            var fetch = t.In(t.Alice, ZoneType.Battlefield, Fetch[type]);
            var sent = false;
            await t.RunAsync(p =>
            {
                if (sent || !t.AliceTurn || !t.IsMain || t.StackCount > 0) return null;
                sent = true;
                return new ActivateAbilityCommand(fetch.InstanceId, ((Permanent)fetch).Abilities.OfType<ActivatedAbility>().Single().Id);
            }, maxTurns: 1);

            var found = (Permanent)t.In(t.Alice, ZoneType.Battlefield, name);
            found.IsTapped.Should().BeTrue($"{type} finds it and it enters tapped");
            found.GetEffectiveSubtypes().Should().Contain(Enum.Parse<CardSubtype>(a)).And.Contain(Enum.Parse<CardSubtype>(b));
            found.Abilities.OfType<ManaAbility>().Select(m => m.ManaGenerated)
                .Should().BeEquivalentTo([ManaCost.Parse(Colour[a]), ManaCost.Parse(Colour[b])]);
        }
    }

    /// <summary>CR 305.7, 614.12 — under Blood Moon it enters as a Mountain that lost its text: not tapped, no surveil,
    /// {R} alone.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task UnderBloodMoon_ItDoesNotSurveil_AndAddsOnlyRed(string name, int seats)
    {
        using var game = Seats(seats);
        await game.EnterAsync(game.Bob, "Blood Moon");
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var top = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
        await game.ResolveAsync();

        card.IsTapped.Should().BeFalse();
        top.Zone.Should().Be(ZoneType.Library);
        (await game.ActAsync(game.Alice, new PriorityAction.ActivateManaAbility(card,
            EffectiveManaAbilities.For(card, game.Services.Effects, game.Alice).Should().ContainSingle().Subject))).Should().BeTrue();
        game.Alice.ManaPool.Counts.Should().Be(ManaCounts.Of(ManaCost.Parse("R")));
    }

    /// <summary>CR 614.6 — Rest in Peace exiles the card surveil would put in the graveyard.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task WithRestInPeace_TheSurveilledCardIsExiled(string name, int seats)
    {
        using var game = Seats(seats);
        game.Place(game.Bob, "Rest in Peace");
        var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
        var top = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([top], []));

        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
        await game.ResolveAsync();

        top.Zone.Should().Be(ZoneType.Exile);
    }

    /// <summary>CR 707.2, 707.5 — a token copy and a land that enters as a copy are tapped and surveil.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task ATokenCopyAndACopyingLand_SurveilAgain(string name, int seats)
    {
        using var game = Seats(seats);
        var original = (Permanent)game.Place(game.Bob, name);
        var first = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([first], []));
        Permanent token;
        using (game.Game.EnterScope())
            token = TokenFactory.CreateCopies(original, game.Alice, zones: game.Services.Zones).Should().ContainSingle().Subject;
        await game.ResolveAsync();

        token.IsTapped.Should().BeTrue();
        first.Zone.Should().Be(ZoneType.Graveyard);

        var second = game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
        game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision([second], []));
        game.Script(game.Alice).QueueFromPile(_ => original);
        var vesuva = (Permanent)game.Place(game.Alice, "Vesuva", ZoneType.Hand);
        (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(vesuva))).Should().BeTrue();
        await game.ResolveAsync();

        vesuva.IsTapped.Should().BeTrue();
        second.Zone.Should().Be(ZoneType.Graveyard);
    }

    /// <summary>A fork taken with the trigger on the stack surveils on its own copy of the game.</summary>
    [Theory]
    [MemberData(nameof(LandNames))]
    public async Task AForkWithTheTriggerOnTheStack_SurveilsOnItsOwnCopy(string name)
    {
        using var live = new TestGame();
        var card = (Permanent)live.Place(live.Alice, name, ZoneType.Hand);
        var top = live.Place(live.Alice, "Grizzly Bears", ZoneType.Library);
        (await live.ActAsync(live.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();

        var agents = new Dictionary<string, ScriptedAgent>(StringComparer.Ordinal);
        var fork = SandboxGame.From(live.Game.Players, new GameRandom(101),
            player => agents[player.Name] = new ScriptedAgent { PlainAnswers = true },
            live.Game.Services.Stack, live.Game.Services.TurnState, EmbeddedCardRepository.Shared);
        var alice = fork.State.Players[0];
        var copiedTop = fork.State.CardMap[top.InstanceId];
        agents[alice.Name].QueueSurveilDecision(new SurveilAction.SurveilDecision([copiedTop], []));
        using (fork.Driver.Open()) await fork.Driver.PriorityRoundAsync();

        copiedTop.Zone.Should().Be(ZoneType.Graveyard);
        top.Zone.Should().Be(ZoneType.Library);
    }

    /// <summary>A game saved with the surveil asked and not answered replays to the same question.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task SavedWithTheSurveilPending_ItReplaysToTheSameQuestion(string name, int seats)
    {
        const int seed = 6614;
        GameFacade Position() => Table(seats, new Seat(Hand: [name], Library: ["Grizzly Bears", "Island", "Wastes"])).Facade;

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
            while (!(played && prompt.PlayerId == live.Alice.Id && prompt.LegalActions is null))
            {
                GameCommand command = !played && prompt.PlayerId == live.Alice.Id
                        && prompt.LegalActions?.PlayableLandIds.Contains(card.InstanceId) == true
                    ? new PlayLandCommand(card.InstanceId)
                    : SnapshotReplayTests.NextCommand(live, prompt);
                played |= command is PlayLandCommand;
                await live.SubmitAsync(command with { PlayerId = prompt.PlayerId }).WaitAsync(HangGuard.Bound);
                prompt = await Read(prompts.Reader);
            }

            var saved = JsonSerializer.Deserialize<GameSnapshot>(JsonSerializer.Serialize(live.SaveSnapshot()))!;
            var replayPrompts = Channel.CreateUnbounded<PromptDto>();
            using var replayIds = DeterministicIdScope.Push(new DeterministicIdSource(seed));
            using var replay = await GameFacade.FromSnapshot(saved, Position,
                f => f.SubscribePrompts(p => replayPrompts.Writer.TryWrite(p)), stop.Token).WaitAsync(HangGuard.Bound);

            var again = await Read(replayPrompts.Reader);
            while (replayPrompts.Reader.TryRead(out var later)) again = later;
            again.ExpectedKinds.Should().Equal(prompt.ExpectedKinds);
            again.PlayerId.Should().Be(replay.Alice.Id);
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

    /// <summary>CR 401.2 — the bot's answer does not depend on the cards under the one it looks at, and it answers.</summary>
    [Theory]
    [MemberData(nameof(LandsAtSeats))]
    public async Task TheBotsAnswer_DoesNotReadTheCardsUnderneath(string name, int seats)
    {
        var answers = new List<ZoneType>();
        foreach (var under in new[] { "Island", "Lightning Bolt" })
        {
            using var game = Seats(seats);
            var card = (Permanent)game.Place(game.Alice, name, ZoneType.Hand);
            game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
            game.Place(game.Alice, under, ZoneType.Library);
            var top = game.Alice.Zones.Library.GetCards().First();
            (await game.ActAsync(game.Alice, new PriorityAction.PlayLand(card))).Should().BeTrue();
            game.SetAgent(game.Alice, Majik.Bot.BotSeat.Create(game.Alice, "Burn", 7));
            await game.ResolveAsync();

            game.Services.Stack.GetAll().Should().BeEmpty();
            answers.Add(top.Zone);
        }

        answers.Distinct().Should().ContainSingle();
    }

    public static TheoryData<string, string, int, int> EntryCards()
    {
        var data = new TheoryData<string, string, int, int>();
        foreach (var seats in new[] { 2, 4 })
        {
            data.Add("A.I.M. Synthoids", "surveil", 2, seats);
            data.Add("Bronze Walrus", "scry", 2, seats);
            data.Add("Wakandan Drone Flock", "scry", 2, seats);
            data.Add("Surveillance Room", "surveil", 1, seats);
        }

        return data;
    }

    /// <summary>CR 701.22, 701.25 — the chosen cards go and the rest are on top in the chosen order, with a full, a short
    /// and an empty library, for the player who controls it, though the card is another's (CR 108.3, 109.5).</summary>
    [Theory]
    [MemberData(nameof(EntryCards))]
    public async Task ItsEntry_LooksAtItsNumber_AndPutsThemWhereChosen(string name, string verb, int count, int seats)
    {
        foreach (var library in new[] { 0, 1, 4 })
        {
            using var game = Seats(seats);
            var card = (Permanent)game.Place(game.Bob, name, ZoneType.Hand);
            for (var i = 0; i < library; i++) game.Place(game.Alice, "Grizzly Bears", ZoneType.Library);
            game.Place(game.Bob, "Island", ZoneType.Library);
            var before = game.Alice.Zones.Library.GetCards().ToArray();
            var looked = before.Take(count).ToArray();
            // The first of them leaves the top; the rest come back in the other order.
            var away = looked.Take(1).ToArray();
            var kept = looked.Skip(1).Reverse().ToArray();
            if (looked.Length > 0 && verb == "scry")
                game.Script(game.Alice).QueueScryDecision(new ScryAction.ScryDecision(away, kept));
            else if (looked.Length > 0)
                game.Script(game.Alice).QueueSurveilDecision(new SurveilAction.SurveilDecision(away, kept));

            using (game.Game.EnterScope())
                game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
            await game.ResolveAsync();

            var rest = before.Skip(looked.Length);
            var expected = verb == "scry" ? kept.Concat(rest).Concat(away) : kept.Concat(rest);
            game.Alice.Zones.Library.GetCards().Should().Equal(expected);
            game.Alice.Zones.Graveyard.GetCards().Should().Equal(verb == "surveil" ? away : []);
            game.Bob.Zones.Library.GetCards().Should().HaveCount(1);
            game.Alice.HasLost.Should().BeFalse();
        }
    }

    /// <summary>"Scry 2, then draw a card" with an empty library loses at the next check, for the draw alone (CR 121.4,
    /// 704.5b).</summary>
    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task OmenOfTheSea_WithAnEmptyLibrary_LosesForItsDraw(int seats)
    {
        using var game = Seats(seats);
        var card = (Permanent)game.Place(game.Alice, "Omen of the Sea", ZoneType.Hand);
        using (game.Game.EnterScope())
            game.Services.Zones.MoveCard(card, ZoneType.Hand, ZoneType.Battlefield, game.Alice);
        await game.ResolveAsync();

        game.Alice.HasLost.Should().BeTrue();
    }

    private static LiveTable Table(int seats, Seat alice) =>
        seats == 2 ? LiveTable.Create(alice, new Seat()) : LiveTable.Create(alice, new Seat(), new Seat(), new Seat());

    private static TestGame Seats(int seats) =>
        seats == 2 ? new TestGame() : new TestGame(carol: new TestSeat(), dave: new TestSeat());
}
